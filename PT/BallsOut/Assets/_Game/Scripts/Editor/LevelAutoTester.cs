using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace BallsOut.EditorTools
{
    // Plays configured levels in edit mode with a search bot driving the real runtime systems
    // (simulation, collection, movement, locks, ice, chains, feeders). Reports solvability and
    // the simulated time the bot needed against each level's time limit.
    public static class LevelAutoTester
    {
        private const string RuntimePrefabPath = "Assets/_Game/Content/GridAndBox/ExampleLevelRuntime.prefab";
        private const string ConfigPath = "Assets/Scripts/LevelConfig.asset";
        private const float Dt = 0.08f;
        // Seconds a player needs per drag on top of the simulation time.
        private const float HumanSecondsPerMove = 1.5f;
        private const int MaxMoves = 80;
        public static float LevelBudgetSeconds = 200f;
        private const float SettleLimitSeconds = 90f;
        private static string OutputFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp/LevelAutoTest"));

        [MenuItem("Tools/Balls Out/Auto Test Levels 1-50")]
        private static void RunMenu() => Start(1, 50);

        private static double nextPoll;
        private static List<Move> opening = new List<Move>();

        private static List<Move> ParseMoves(string moves) => moves.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim().Split(' '))
            .Select(p => new Move { Box = p[0], Target = new Vector2Int(int.Parse(p[1]), int.Parse(p[2])) }).ToList();

        // Polled like LevelPreviewCapture: a test can be requested from outside the editor by writing
        // level numbers ("29 33 34") to Temp/LevelAutoTest/test.request. A second line "U_1 1 8;Y_1 1 6" gives
        // moves the bot plays first, for levels whose key rearrangement is deeper than it can search.
        [InitializeOnLoadMethod]
        private static void WatchRequests()
        {
            EditorApplication.update += () =>
            {
                if (EditorApplication.timeSinceStartup < nextPoll) return;
                nextPoll = EditorApplication.timeSinceStartup + 1.0;
                string request = Path.Combine(OutputFolder, "test.request");
                if (!File.Exists(request) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                // Import external edits first; a script change reloads the domain and the next poll starts the test.
                AssetDatabase.Refresh();
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                string[] lines = File.ReadAllLines(request);
                File.Delete(request);
                int[] numbers = lines[0].Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
                opening = lines.Length > 1 ? ParseMoves(lines[1]) : new List<Move>();
                StartLevels(numbers);
            };
        }

        // Runs one level per editor update so the editor (and its command server) stays responsive.
        public static string Start(int from, int to) => StartLevels(Enumerable.Range(from, to - from + 1).ToArray());

        public static string StartLevels(params int[] numbers)
        {
            Directory.CreateDirectory(OutputFolder);
            string done = Path.Combine(OutputFolder, "done.txt");
            if (File.Exists(done)) File.Delete(done);
            int index = 0;
            var config = AssetDatabase.LoadAssetAtPath<LevelConfig>(ConfigPath);
            var all = new List<Result>();
            void Pump()
            {
                if (EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (index >= numbers.Length || numbers[index] > config.UniqueLevelCount)
                {
                    EditorApplication.update -= Pump;
                    File.WriteAllText(done, "done");
                    return;
                }
                int n = numbers[index++];
                string single = Run(n, n, all);
                File.WriteAllText(Path.Combine(OutputFolder, "report.md"), Report(all));
            }
            EditorApplication.update += Pump;
            return "started";
        }

        // ASCII board after the given moves ("BoxId x y;BoxId x y").
        public static string Dump(int number, string moves = "")
        {
            var config = AssetDatabase.LoadAssetAtPath<LevelConfig>(ConfigPath);
            var level = config.Levels[number - 1] as LevelDefinition;
            var s = new Session(AssetDatabase.LoadAssetAtPath<GameObject>(RuntimePrefabPath));
            try
            {
                s.Load(level);
                s.Settle();
                foreach (string part in moves.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] p = part.Trim().Split(' ');
                    bool ok = s.Apply(new Move { Box = p[0], Target = new Vector2Int(int.Parse(p[1]), int.Parse(p[2])) });
                    s.Settle();
                    if (!ok) return "move failed: " + part + "\n" + s.Ascii();
                }
                return s.Ascii();
            }
            finally { s.Dispose(); }
        }

        public static string Run(int from, int to, List<Result> results = null)
        {
            Directory.CreateDirectory(OutputFolder);
            var config = AssetDatabase.LoadAssetAtPath<LevelConfig>(ConfigPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RuntimePrefabPath);
            Camera camera = Camera.main;
            Vector3 camPos = camera != null ? camera.transform.position : default;
            float camSize = camera != null ? camera.orthographicSize : 0f;
            results ??= new List<Result>();
            var main = new Session(prefab);
            var probe = new Session(prefab);
            try
            {
                for (int n = from; n <= to && n <= config.UniqueLevelCount; n++)
                {
                    var level = config.Levels[n - 1] as LevelDefinition;
                    var result = TestLevel(n, level, main, probe);
                    results.Add(result);
                    File.WriteAllText(Path.Combine(OutputFolder, "report.md"), Report(results));
                    Debug.Log($"[AutoTest] L{n} {result.Status} moves={result.Moves.Count} t={result.TotalSeconds:0}s/{result.Limit:0}s {result.Note}");
                }
            }
            finally
            {
                main.Dispose();
                probe.Dispose();
                if (camera != null)
                {
                    camera.transform.position = camPos;
                    camera.orthographicSize = camSize;
                }
            }
            string report = Report(results);
            File.WriteAllText(Path.Combine(OutputFolder, "report.md"), report);
            return report;
        }

        public sealed class Result
        {
            public int Number;
            public string Name;
            public string Status;
            public string Note = "";
            public string Difficulty;
            public float SimSeconds;
            public float TotalSeconds;
            public float Limit;
            public int Balls, Boxes;
            public string Features;
            public double WallMs;
            public int Evaluations;
            public int Backtracks;
            public List<Move> Moves = new List<Move>();
            public string Collected;
        }

        public struct Move
        {
            public string Box;
            public Vector2Int Target;
            public override string ToString() => $"{Box}->({Target.x},{Target.y})";
        }

        private static Result TestLevel(int number, LevelDefinition level, Session main, Session probe)
        {
            var watch = Stopwatch.StartNew();
            var r = new Result { Number = number, Name = level != null ? level.name : "null" };
            if (level == null) { r.Status = "ERROR"; r.Note = "not a LevelDefinition"; return r; }
            r.Difficulty = level.Difficulty.ToString();
            float bonus = number <= 25 ? 30f : 0f;
            r.Limit = level.TimeLimitSeconds > 0 ? level.TimeLimitSeconds + bonus : 0f;
            var errors = new List<string>();
            LevelValidator.Validate(level, errors);
            if (errors.Count > 0) { r.Status = "INVALID"; r.Note = string.Join("; ", errors); return r; }
            r.Features = Features(level);
            if (!main.Load(level)) { r.Status = "ERROR"; r.Note = "LoadLevel failed"; return r; }
            r.Balls = main.Total;
            r.Boxes = main.Rt.Boxes.Count;
            if (!main.Settle()) { r.Status = "STUCK"; r.Note = "initial pile never settles"; return r; }
            var history = new List<Move>();
            foreach (Move m in opening)
            {
                if (!main.Apply(m)) { r.Status = "ERROR"; r.Note = $"opening move {m} is blocked; " + main.Describe(); return r; }
                main.Settle();
                history.Add(m);
            }
            var visited = new HashSet<string> { main.StateKey() };
            var stack = new List<(List<Move> history, List<List<Move>> alternatives)>();
            List<Move> furthest = new List<Move>();
            int furthestScore = -1;
            string furthestState = "";
            while (!main.Won)
            {
                if (watch.Elapsed.TotalSeconds > LevelBudgetSeconds) { r.Note = "search budget exceeded; "; break; }
                List<List<Move>> options = history.Count < MaxMoves
                    ? Options(level, main, probe, history, visited, ref r.Evaluations)
                    : new List<List<Move>>();
                if (options.Count > 0)
                {
                    stack.Add((new List<Move>(history), options.Skip(1).Take(3).ToList()));
                    foreach (Move m in options[0])
                    {
                        main.Apply(m);
                        main.Settle();
                    }
                    history.AddRange(options[0]);
                    visited.Add(main.StateKey());
                    continue;
                }
                if (main.Score > furthestScore)
                {
                    furthestScore = main.Score;
                    furthest = new List<Move>(history);
                    furthestState = main.Describe();
                }
                r.Backtracks++;
                while (stack.Count > 0 && stack[stack.Count - 1].alternatives.Count == 0) stack.RemoveAt(stack.Count - 1);
                if (stack.Count == 0) break;
                var node = stack[stack.Count - 1];
                List<Move> alt = node.alternatives[0];
                node.alternatives.RemoveAt(0);
                history = new List<Move>(node.history);
                history.AddRange(alt);
                main.Replay(level, node.history, alt);
                visited.Add(main.StateKey());
            }
            bool won = main.Won;
            if (!won && furthestScore > main.Score)
            {
                history = furthest;
                main.Replay(level, history, new List<Move>());
            }
            r.Moves = history;
            r.SimSeconds = main.Clock;
            r.TotalSeconds = main.Clock + history.Count * HumanSecondsPerMove;
            r.Collected = $"{main.Collected}/{main.Total}";
            if (won)
            {
                r.Status = r.Limit > 0 && r.TotalSeconds > r.Limit ? "SLOW" : "PASS";
            }
            else
            {
                r.Status = "FAIL";
                r.Note += "furthest: " + main.Describe();
            }
            r.WallMs = watch.Elapsed.TotalMilliseconds;
            return r;
        }

        // Move sequences that collect something, best first: single moves ranked by a pile heuristic
        // and simulated, then multi-move box rearrangements found by a static search.
        private static List<List<Move>> Options(LevelDefinition level, Session main, Session probe, List<Move> history,
            HashSet<string> visited, ref int evals)
        {
            var found = new List<(List<Move> seq, float value)>();
            int baseScore = main.Score;
            var seen = new HashSet<string>();
            int count = 0;
            void Consider(IEnumerable<(List<Move> seq, float h)> set)
            {
                foreach (var (seq, h) in set)
                {
                    count++;
                    if (!probe.Replay(level, history, seq)) continue;
                    string key = probe.StateKey();
                    if (visited.Contains(key) || !seen.Add(key)) continue;
                    int gain = probe.Score - baseScore;
                    if (gain <= 0 && !probe.Won) continue;
                    found.Add((seq, gain + (probe.Won ? 100000 : 0) + h * 0.001f - seq.Count * 0.5f - (probe.Stranded() ? 10000 : 0)));
                }
            }
            List<(Move move, float h)> candidates = main.Candidates();
            var ordered = candidates.OrderByDescending(c => c.h).Select(c => (new List<Move> { c.move }, c.h)).ToList();
            Consider(ordered.Where(c => c.h > 0).Take(6));
            if (found.Count == 0) Consider(ordered.Where(c => c.h > 0).Skip(6));
            if (found.Count == 0) Consider(ordered.Where(c => c.h <= 0));
            if (found.Count == 0)
            {
                var singles = new HashSet<string>(candidates.Where(c => c.h > 0).Select(c => c.move.ToString()));
                Consider(main.TargetedPlans().Select(p => (p, 2f)));
                if (found.Count == 0) Consider(main.RepositionPlans(singles).Select(p => (p, 1f)));
            }
            evals += count;
            return found.OrderByDescending(f => f.value).Select(f => f.seq).ToList();
        }

        private static string Features(LevelDefinition level)
        {
            var f = new List<string>();
            if (level.boxes.Any(b => b.startsLocked || !string.IsNullOrEmpty(b.lockId))) f.Add("lock");
            if (level.boxes.Any(b => b.iceCount > 0)) f.Add("ice");
            if (level.boxes.Any(b => b.innerColor != null)) f.Add("layer");
            if (level.boxes.Any(b => b.moveAxis != BoxMoveAxis.Free)) f.Add("axis");
            if (level.links != null && level.links.Count > 0) f.Add("chain");
            if (level.HasObstacles) f.Add("stone");
            if (level.HasFeeders) f.Add("tube");
            if (level.HasConveyor) f.Add("conveyor");
            if (level.reservoirDividerColumns != null && level.reservoirDividerColumns.Count > 0) f.Add("divider");
            return string.Join(",", f);
        }

        private static string Report(List<Result> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Balls Out auto test");
            sb.AppendLine();
            sb.AppendLine($"PASS {results.Count(r => r.Status == "PASS")}, SLOW {results.Count(r => r.Status == "SLOW")}, " +
                $"FAIL {results.Count(r => r.Status == "FAIL")}, other {results.Count(r => r.Status != "PASS" && r.Status != "SLOW" && r.Status != "FAIL")}");
            sb.AppendLine();
            sb.AppendLine("| # | Level | Diff | Features | Balls | Boxes | Status | Moves | Bot time (s) | Limit (s) | Collected | Note |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var r in results)
                sb.AppendLine($"| {r.Number} | {r.Name} | {r.Difficulty} | {r.Features} | {r.Balls} | {r.Boxes} | {r.Status} | {r.Moves.Count}{(r.Backtracks > 0 ? $" (bt {r.Backtracks})" : "")} | " +
                    $"{r.TotalSeconds:0} | {(r.Limit > 0 ? r.Limit.ToString("0") : "-")} | {r.Collected} | {r.Note} |");
            sb.AppendLine();
            sb.AppendLine("## Solutions");
            foreach (var r in results)
                sb.AppendLine($"- L{r.Number}: {string.Join(" ", r.Moves)}");
            return sb.ToString();
        }

        // One edit-mode runtime instance driven tick by tick.
        private sealed class Session : IDisposable
        {
            private static readonly Type KeyType = typeof(BallBoxLevelRuntime).Assembly.GetType("BallsOut.BoxKeyVisual");
            private static readonly FieldInfo KeyArrived = KeyType?.GetField("arrived", BindingFlags.NonPublic | BindingFlags.Instance);
            private readonly GameObject instance;
            public BallBoxLevelRuntime Rt { get; }
            public float Clock { get; private set; }
            public int Total { get; private set; }
            private LevelDefinition loaded;

            public Session(GameObject prefab)
            {
                instance = Object.Instantiate(prefab);
                instance.hideFlags = HideFlags.HideAndDontSave;
                Rt = instance.GetComponent<BallBoxLevelRuntime>();
            }

            public void Dispose()
            {
                if (instance != null) Object.DestroyImmediate(instance);
            }

            public bool Load(LevelDefinition level)
            {
                Clock = 0f;
                loaded = level;
                if (!Rt.LoadLevel(level)) return false;
                Total = Rt.Balls.Count + Rt.Feeder.Remaining + Rt.Conveyor.Remaining;
                return true;
            }

            public int Remaining => Rt.Balls.Count + Rt.Feeder.Remaining + Rt.Conveyor.Remaining;
            public int Collected => Total - Remaining;
            public int Score => Collected + 30 * (Rt.Boxes.Count - Rt.Completion.RemainingBoxes);
            public bool Won => Remaining == 0 && Rt.Completion.RemainingBoxes == 0;

            private bool Settled => !Rt.Movement.IsDragging && Rt.Simulation.IsStable && !Rt.Simulation.IsAnimating &&
                !Rt.Fill.IsAnimating && !Rt.Completion.IsAnimating;

            private void Step()
            {
                Rt.Movement.Advance(Dt);
                Rt.Simulation.Advance(Dt);
                Clock += Dt;
                DeliverKeys();
            }

            // Key flights are frame-driven visuals; hand them over at once (plus their flight time).
            private void DeliverKeys()
            {
                if (KeyType == null) return;
                foreach (Component key in Rt.GetComponentsInChildren(KeyType, true))
                {
                    var callback = KeyArrived.GetValue(key) as Action;
                    if (callback == null) continue;
                    KeyArrived.SetValue(key, null);
                    Object.DestroyImmediate(key.gameObject);
                    Clock += 1.2f;
                    callback();
                }
            }

            public bool Settle()
            {
                float start = Clock;
                do
                {
                    Step();
                    if (Clock - start > SettleLimitSeconds) return false;
                } while (!Settled);
                return true;
            }

            public bool Replay(LevelDefinition level, List<Move> history, List<Move> extra)
            {
                if (!Load(level) || !Settle()) return false;
                foreach (Move m in history)
                {
                    Apply(m);
                    if (!Settle()) return false;
                }
                foreach (Move m in extra)
                {
                    if (!Apply(m)) return false;
                    if (!Settle()) return false;
                }
                return true;
            }

            // Static search over box positions only (the pile cannot change while no box collects):
            // sequences of up to four moves that bring some box under matching balls.
            public List<List<Move>> RepositionPlans(HashSet<string> skipLast, int maxDepth = 4, int maxExpand = 4000, int maxPlans = 12)
            {
                var plans = new List<List<Move>>();
                var movable = Rt.Boxes.Where(b => !b.IsRemoved && b.IsPlaced && b.CanMove).ToList();
                if (movable.Count == 0) return plans;
                var fixedCells = new HashSet<Vector2Int>();
                foreach (BoxController b in Rt.Boxes)
                    if (!b.IsRemoved && b.IsPlaced && !movable.Contains(b))
                        foreach (Vector2Int o in b.Shape.Cells) fixedCells.Add(b.Origin + o);
                var start = movable.Select(b => b.Origin).ToArray();
                var queue = new Queue<(Vector2Int[] pos, List<Move> path)>();
                var seenStates = new HashSet<string> { string.Join("|", start) };
                queue.Enqueue((start, new List<Move>()));
                int expanded = 0;
                while (queue.Count > 0 && expanded++ < maxExpand)
                {
                    var (pos, path) = queue.Dequeue();
                    for (int i = 0; i < movable.Count; i++)
                    {
                        var occupied = new HashSet<Vector2Int>(fixedCells);
                        for (int j = 0; j < movable.Count; j++)
                            if (j != i) foreach (Vector2Int o in movable[j].Shape.Cells) occupied.Add(pos[j] + o);
                        foreach (Vector2Int origin in StaticReach(movable[i], pos[i], occupied))
                        {
                            if (origin == pos[i]) continue;
                            var next = (Vector2Int[])pos.Clone();
                            next[i] = origin;
                            if (!seenStates.Add(string.Join("|", next))) continue;
                            var move = new Move { Box = movable[i].Id, Target = origin };
                            var nextPath = new List<Move>(path) { move };
                            if (Heuristic(movable[i], origin) > 0 && !(path.Count == 0 && skipLast.Contains(move.ToString())))
                            {
                                plans.Add(nextPath);
                                if (plans.Count >= maxPlans) return plans;
                                continue;
                            }
                            if (nextPath.Count < maxDepth) queue.Enqueue((next, nextPath));
                        }
                    }
                }
                return plans;
            }

            // For each box and each spot under matching balls: clear the boxes in the way of a relaxed
            // path by parking them elsewhere, then move the box there.
            public List<List<Move>> TargetedPlans(int maxPlans = 16)
            {
                var plans = new List<List<Move>>();
                var movable = Rt.Boxes.Where(b => !b.IsRemoved && b.IsPlaced && b.CanMove).ToList();
                var fixedCells = new HashSet<Vector2Int>();
                foreach (BoxController b in Rt.Boxes)
                    if (!b.IsRemoved && b.IsPlaced && !movable.Contains(b))
                        foreach (Vector2Int o in b.Shape.Cells) fixedCells.Add(b.Origin + o);
                HashSet<Vector2Int> Cells(BoxController b, Vector2Int origin) => new HashSet<Vector2Int>(b.Shape.Cells.Select(o => origin + o));
                var targets = new List<(BoxController box, Vector2Int target, float h)>();
                foreach (BoxController b in movable)
                    foreach (Vector2Int t in StaticReach(b, b.Origin, fixedCells))
                    {
                        float h = Heuristic(b, t);
                        if (h > 0 && t != b.Origin) targets.Add((b, t, h));
                    }
                foreach (var (box, target, _) in targets.OrderByDescending(t => t.h))
                {
                    if (plans.Count >= maxPlans) break;
                    // Relaxed path, then the footprint it sweeps.
                    List<Vector2Int> path = StaticPath(box, box.Origin, target, fixedCells);
                    if (path == null) continue;
                    var swept = new HashSet<Vector2Int>();
                    foreach (Vector2Int at in path) swept.UnionWith(Cells(box, at));
                    var blockers = movable.Where(o => o != box && Cells(o, o.Origin).Overlaps(swept)).ToList();
                    if (blockers.Count == 0 || blockers.Count > 3) continue;
                    var positions = movable.ToDictionary(b => b, b => b.Origin);
                    var plan = new List<Move>();
                    bool ok = true;
                    foreach (BoxController blocker in blockers)
                    {
                        var occupied = new HashSet<Vector2Int>(fixedCells);
                        foreach (var kv in positions) if (kv.Key != blocker) occupied.UnionWith(Cells(kv.Key, kv.Value));
                        Vector2Int? park = null;
                        // Farthest parking spot first (reach order is breadth-first).
                        foreach (Vector2Int spot in StaticReach(blocker, positions[blocker], occupied).Reverse())
                        {
                            if (Cells(blocker, spot).Overlaps(swept)) continue;
                            park = spot;
                            break;
                        }
                        if (park == null) { ok = false; break; }
                        positions[blocker] = park.Value;
                        plan.Add(new Move { Box = blocker.Id, Target = park.Value });
                    }
                    if (!ok) continue;
                    var finalOccupied = new HashSet<Vector2Int>(fixedCells);
                    foreach (var kv in positions) if (kv.Key != box) finalOccupied.UnionWith(Cells(kv.Key, kv.Value));
                    if (StaticPath(box, box.Origin, target, finalOccupied) == null) continue;
                    plan.Add(new Move { Box = box.Id, Target = target });
                    plans.Add(plan);
                }
                return plans;
            }

            private List<Vector2Int> StaticPath(BoxController box, Vector2Int from, Vector2Int to, HashSet<Vector2Int> occupied)
            {
                // BFS with parents over the same reach rules.
                var parent = new Dictionary<Vector2Int, Vector2Int> { [from] = from };
                var q = new Queue<Vector2Int>();
                q.Enqueue(from);
                Vector2Int[] dirs = { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
                int lower = Rt.Board.Definition.lowerGridHeight;
                while (q.Count > 0)
                {
                    Vector2Int at = q.Dequeue();
                    if (at == to) break;
                    foreach (Vector2Int d in dirs)
                    {
                        if (box.MoveAxis == BoxMoveAxis.Horizontal && d.y != 0 || box.MoveAxis == BoxMoveAxis.Vertical && d.x != 0) continue;
                        Vector2Int n = at + d;
                        if (parent.ContainsKey(n)) continue;
                        bool fits = box.Shape.Cells.All(o =>
                        {
                            Vector2Int c = n + o;
                            return c.y >= 0 && c.y < lower && Rt.Board.GetCell(c) == CellKind.Usable && !Rt.Board.IsObstructed(c) && !occupied.Contains(c);
                        });
                        if (!fits) continue;
                        parent[n] = at;
                        q.Enqueue(n);
                    }
                }
                if (!parent.ContainsKey(to)) return null;
                var path = new List<Vector2Int>();
                for (Vector2Int at = to; ; at = parent[at]) { path.Add(at); if (at == from) break; }
                path.Reverse();
                return path;
            }

            private IEnumerable<Vector2Int> StaticReach(BoxController box, Vector2Int from, HashSet<Vector2Int> occupied)
            {
                BoardGrid board = Rt.Board;
                int lower = board.Definition.lowerGridHeight;
                bool Fits(Vector2Int origin)
                {
                    foreach (Vector2Int o in box.Shape.Cells)
                    {
                        Vector2Int c = origin + o;
                        if (c.y < 0 || c.y >= lower || board.GetCell(c) != CellKind.Usable || board.IsObstructed(c) || occupied.Contains(c))
                            return false;
                    }
                    return true;
                }
                Vector2Int[] dirs = box.MoveAxis == BoxMoveAxis.Horizontal ? new[] { Vector2Int.left, Vector2Int.right }
                    : box.MoveAxis == BoxMoveAxis.Vertical ? new[] { Vector2Int.up, Vector2Int.down }
                    : new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
                var seen = new HashSet<Vector2Int> { from };
                var q = new Queue<Vector2Int>();
                q.Enqueue(from);
                while (q.Count > 0)
                {
                    Vector2Int at = q.Dequeue();
                    yield return at;
                    foreach (Vector2Int d in dirs)
                    {
                        Vector2Int n = at + d;
                        if (seen.Contains(n) || !Fits(n)) continue;
                        seen.Add(n);
                        q.Enqueue(n);
                    }
                }
            }

            private BoxController Find(string id) => Rt.Boxes.FirstOrDefault(b => b.Id == id && !b.IsRemoved);

            public bool Apply(Move move)
            {
                BoxController box = Find(move.Box);
                if (box == null || !box.CanMove) return false;
                List<Vector2Int> path = Path(box, move.Target);
                if (path == null) return false;
                BoardGrid board = Rt.Board;
                if (!Rt.Movement.Begin(board.CellToWorld(box.Origin), box)) return false;
                foreach (Vector2Int cell in path) Rt.Movement.Drag(board.CellToWorld(cell));
                Rt.Movement.Release();
                int guard = 0;
                while (Rt.Movement.IsDragging && guard++ < 100) Step();
                return true;
            }

            private Dictionary<Vector2Int, Vector2Int> Reach(BoxController box)
            {
                var parent = new Dictionary<Vector2Int, Vector2Int> { [box.Origin] = box.Origin };
                var queue = new Queue<Vector2Int>();
                queue.Enqueue(box.Origin);
                Vector2Int[] dirs = box.MoveAxis == BoxMoveAxis.Horizontal ? new[] { Vector2Int.left, Vector2Int.right }
                    : box.MoveAxis == BoxMoveAxis.Vertical ? new[] { Vector2Int.up, Vector2Int.down }
                    : new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
                while (queue.Count > 0)
                {
                    Vector2Int at = queue.Dequeue();
                    foreach (Vector2Int d in dirs)
                    {
                        Vector2Int next = at + d;
                        if (parent.ContainsKey(next) || !Rt.Board.CanPlace(box, next, Rt.Balls)) continue;
                        parent[next] = at;
                        queue.Enqueue(next);
                    }
                }
                return parent;
            }

            private List<Vector2Int> Path(BoxController box, Vector2Int target)
            {
                var parent = Reach(box);
                if (!parent.ContainsKey(target)) return null;
                var path = new List<Vector2Int>();
                for (Vector2Int at = target; at != box.Origin; at = parent[at]) path.Add(at);
                path.Reverse();
                return path;
            }

            public List<(Move move, float h)> Candidates()
            {
                var list = new List<(Move move, float h)>();
                foreach (BoxController box in Rt.Boxes)
                {
                    if (box.IsRemoved || !box.CanMove) continue;
                    foreach (Vector2Int origin in Reach(box).Keys)
                    {
                        if (origin == box.Origin && box.HasPlayerInteracted) continue;
                        list.Add((new Move { Box = box.Id, Target = origin }, Heuristic(box, origin)));
                    }
                }
                return list;
            }

            // Matching balls sitting at the bottom of the micro columns above the box's mouth cells.
            private float Heuristic(BoxController box, Vector2Int origin)
            {
                LevelDefinition def = Rt.Board.Definition;
                float score = 0f;
                foreach (Vector2Int offset in box.Shape.Cells)
                {
                    Vector2Int cell = origin + offset;
                    score += SideScore(box, cell, -1) + SideScore(box, cell, 1);
                    int first = def.IsChamber(cell + Vector2Int.up) ? (cell.y + 1) * LevelDefinition.MicroResolution
                        : def.ColumnFirstBallRow(cell.x);
                    if (cell.y != first / LevelDefinition.MicroResolution - 1) continue;
                    for (int mx = cell.x * 4; mx < cell.x * 4 + 4; mx++)
                    {
                        int seen = 0;
                        for (int y = first; y < first + 16 && y < Rt.Balls.Height; y++)
                        {
                            BallState ball = Rt.Balls.Get(new Vector2Int(mx, y));
                            if (ball == null) continue;
                            if (ball.Color != box.ActiveColor) break;
                            seen++;
                        }
                        score += seen;
                    }
                }
                return score;
            }

            // Matching balls in the two columns behind a pocket's or chamber's wall beside this cell.
            private float SideScore(BoxController box, Vector2Int cell, int direction)
            {
                Vector2Int macro = cell + new Vector2Int(direction, 0);
                if (Rt.Board.GetCell(macro) != CellKind.Reservoir) return 0f;
                float score = 0f;
                int edge = direction > 0 ? macro.x * 4 : macro.x * 4 + 3;
                for (int y = macro.y * 4; y < macro.y * 4 + 4; y++)
                    for (int d = 0; d < 2; d++)
                    {
                        BallState ball = Rt.Balls.Get(new Vector2Int(edge + d * direction, y));
                        if (ball != null && ball.Color == box.ActiveColor) score++;
                    }
                return score;
            }

            // A ball resting on the reservoir floor that no remaining box of its colour can ever reach
            // (its mouth plus the straggler magnet's three columns).
            public bool Stranded()
            {
                LevelDefinition def = Rt.Board.Definition;
                var reach = new Dictionary<BallColorDefinition, HashSet<int>>();
                foreach (BoxController box in Rt.Boxes)
                {
                    if (box.IsRemoved || box.CurrentFill >= box.Capacity && !box.HasInnerLayer) continue;
                    var colors = new List<BallColorDefinition> { box.Color };
                    if (box.HasInnerLayer) colors.Add(box.InnerColor);
                    foreach (Vector2Int offset in box.Shape.Cells)
                        for (int ox = -8; ox < def.macroGridWidth + 8; ox++)
                        {
                            int x = ox + offset.x;
                            if (x < 0 || x >= def.macroGridWidth) continue;
                            // A pocket column's mouth is one row lower.
                            int mouthRow = def.ColumnFirstBallRow(x) / LevelDefinition.MicroResolution - 1;
                            bool fits = box.Shape.Cells.All(o =>
                            {
                                var c = new Vector2Int(ox + o.x, mouthRow - offset.y + o.y);
                                return c.y >= 0 && c.y < def.lowerGridHeight && Rt.Board.GetCell(c) == CellKind.Usable;
                            });
                            if (!fits) continue;
                            if (box.MoveAxis == BoxMoveAxis.Horizontal && mouthRow - offset.y != box.Origin.y) continue;
                            if (box.MoveAxis == BoxMoveAxis.Vertical && ox != box.Origin.x) continue;
                            foreach (var color in colors)
                            {
                                if (!reach.TryGetValue(color, out var set)) reach[color] = set = new HashSet<int>();
                                for (int mx = x * 4 - 3; mx < x * 4 + 7; mx++) set.Add(mx);
                            }
                        }
                }
                for (int mx = 0; mx < Rt.Balls.Width; mx++)
                {
                    BallState ball = Rt.Balls.Get(new Vector2Int(mx, def.ColumnFirstBallRow(mx / LevelDefinition.MicroResolution)));
                    if (ball == null) continue;
                    if (!reach.TryGetValue(ball.Color, out var set) || !set.Contains(mx)) return true;
                }
                return false;
            }

            public string StateKey()
            {
                var sb = new StringBuilder();
                sb.Append(Remaining).Append('|');
                foreach (BoxController b in Rt.Boxes)
                    sb.Append(b.Id).Append(b.Origin).Append(b.CurrentFill).Append(b.HasPlayerInteracted ? 1 : 0).Append(';');
                return sb.ToString();
            }

            private static string Short(BallColorDefinition c)
            {
                if (c == null) return "?";
                string n = c.name.Replace("Color_Reference", "").Replace("Color_", "");
                return n.Length > 0 ? n.Substring(0, 1) : "?";
            }

            public string Ascii()
            {
                var sb = new StringBuilder();
                BallMicroGrid g = Rt.Balls;
                int first = Rt.Board.Definition.LowestBallRow;
                var divs = Rt.Board.Definition.reservoirDividerColumns;
                sb.AppendLine("dividers: " + string.Join(",", divs ?? new List<int>()) + "  remaining " + Remaining +
                    " feeder " + Rt.Feeder.Remaining);
                for (int y = g.Height - 1; y >= first; y--)
                {
                    sb.Append((y - first).ToString("00")).Append(' ');
                    if ((y & 1) == 1) sb.Append(' ');
                    for (int x = 0; x < g.Width; x++)
                    {
                        var c = new Vector2Int(x, y);
                        BallState b = g.Get(c);
                        sb.Append(b != null ? Short(b.Color).ToLowerInvariant() : g.IsBallCell(c) ? "." : " ");
                        sb.Append(' ');
                    }
                    sb.AppendLine();
                }
                for (int y = Rt.Board.Definition.lowerGridHeight - 1; y >= 0; y--)
                {
                    sb.Append("L").Append(y).Append(' ');
                    for (int x = 0; x < Rt.Board.Width; x++)
                    {
                        var c = new Vector2Int(x, y);
                        BoxController box = Rt.Board.GetBox(c);
                        string cell = Rt.Board.GetCell(c) == CellKind.Reservoir ? "oooo" :
                            Rt.Board.GetCell(c) != CellKind.Usable ? "####" : Rt.Board.IsObstructed(c) ? "SSSS"
                            : box == null ? "  . " : (box.Id + (box.IsFrozen ? "*" : box.IsLocked ? "!" : " ")).PadRight(4).Substring(0, 4);
                        sb.Append(cell).Append("    ");
                    }
                    sb.AppendLine();
                }
                sb.AppendLine(Describe());
                return sb.ToString();
            }

            public string Describe()
            {
                var parts = new List<string>();
                foreach (BoxController b in Rt.Boxes)
                {
                    if (b.IsRemoved) continue;
                    string state = b.IsLocked ? "locked" : b.IsFrozen ? $"ice{b.IceCount}" : b.CanMove ? "free" : "stuck";
                    parts.Add($"{b.Id}[{b.ActiveColor?.name} {b.CurrentFill}/{b.Capacity} {state} @{b.Origin.x},{b.Origin.y}]");
                }
                return $"{Remaining} balls left; boxes: " + string.Join(" ", parts);
            }
        }
    }
}
