using System;
using UnityEngine;

namespace BallsOut
{
    public sealed class BallCollectionSystem
    {
        private readonly BallMicroGrid grid;
        private readonly BoxFillSystem fill;
        private readonly BoxCompletionSystem completion;
        // Lowest ball row per macro column: a pocket column's floor is one macro row lower.
        private readonly int[] firstBallRows;
        // Floor row of the chamber over each macro cell of the grid; -1 elsewhere.
        private readonly int[] chamberRows;
        // Columns a box beside a pocket or chamber reaches into its pile.
        private const int SideReachColumns = 2;
        private readonly int collectionReachRows;
        private readonly int magnetMaxRemaining;
        private readonly int magnetReachRows;
        private readonly int magnetReachColumns;
        private const float MagnetStagger = 0.06f;
        public event Action<BallState, BoxController> OnBallCollected;

        public BallCollectionSystem(BallMicroGrid grid, BoxFillSystem fill, BoxCompletionSystem completion, int sinkReachRows,
            int magnetMaxRemaining = 0, int magnetReachRows = 0, int magnetReachColumns = 0)
        {
            this.grid = grid;
            this.fill = fill;
            this.completion = completion;
            firstBallRows = new int[grid.Board.Width];
            for (int x = 0; x < firstBallRows.Length; x++) firstBallRows[x] = grid.Board.Definition.ColumnFirstBallRow(x);
            chamberRows = new int[grid.Board.Width * grid.Board.Height];
            for (int i = 0; i < chamberRows.Length; i++)
            {
                var macro = new Vector2Int(i % grid.Board.Width, i / grid.Board.Width);
                chamberRows[i] = grid.Board.Definition.IsChamber(macro) ? grid.Board.Definition.ChamberFirstBallRow(macro) : -1;
            }
            // The ordinary downward intake already reaches the lowest two rows.
            collectionReachRows = Mathf.Clamp(sinkReachRows, 2, 3);
            this.magnetMaxRemaining = Mathf.Max(0, magnetMaxRemaining);
            this.magnetReachRows = Mathf.Max(0, magnetReachRows);
            this.magnetReachColumns = Mathf.Max(0, magnetReachColumns);
        }

        // A box needing its last few balls pulls matching ones from close above it.
        // Dragged boxes can do this before gravity advances; standing boxes wait for the pile to settle.
        internal bool PullStragglers(bool inTransitOnly = false)
        {
            if (magnetMaxRemaining <= 0 || magnetReachRows <= 0) return false;
            bool any = false;
            BoxController previous = null;
            for (int x = 0; x < grid.Width; x++)
            {
                BoxController box = MouthBox(x);
                // Each run of mouth columns under one box is handled once, from its left end.
                if (box == null || box == previous) { previous = box; continue; }
                previous = box;
                if (inTransitOnly && !box.IsInTransit || !box.CanCollect(box.ActiveColor) ||
                    box.Capacity - box.CurrentFill > magnetMaxRemaining)
                    continue;
                int right = x;
                while (right + 1 < grid.Width && MouthBox(right + 1) == box) right++;
                any |= PullInto(box, x, right);
            }
            return any;
        }

        // First ball row over a micro column; its mouth is the row below.
        internal int FirstBallRow(int microX)
        {
            int column = Mathf.Clamp(Mathf.FloorToInt((float)microX / LevelDefinition.MicroResolution), 0, firstBallRows.Length - 1);
            return firstBallRows[column];
        }

        // Floor row of the pile this site belongs to: its chamber's, else its column's.
        internal int FirstBallRow(Vector2Int cell)
        {
            int chamber = ChamberRow(BallMicroGrid.ToMacro(cell));
            return chamber >= 0 ? chamber : FirstBallRow(cell.x);
        }

        private int ChamberRow(Vector2Int macro) =>
            grid.Board.Contains(macro) ? chamberRows[macro.y * grid.Board.Width + macro.x] : -1;

        // Signed columns from a ball to the nearest box beside its pocket or chamber that takes it, on the
        // ball's own grid row: 1 = against the wall, negative = the box is on the left, 0 = no such box.
        private int SideOffset(BallState ball)
        {
            if (ball.Cell.y >= grid.Board.Definition.lowerGridHeight * LevelDefinition.MicroResolution) return 0;
            int left = SideDistance(ball, -1), right = SideDistance(ball, 1);
            return left == 0 ? right : right == 0 || left <= right ? -left : right;
        }

        private int SideDistance(BallState ball, int direction)
        {
            Vector2Int macro = BallMicroGrid.ToMacro(ball.Cell);
            while (grid.Board.GetCell(macro) == CellKind.Reservoir) macro.x += direction;
            BoxController box = grid.Board.GetBox(macro);
            if (box == null || !box.CanCollect(ball.Color)) return 0;
            return direction < 0 ? ball.Cell.x - (macro.x + 1) * LevelDefinition.MicroResolution + 1
                : macro.x * LevelDefinition.MicroResolution - ball.Cell.x;
        }

        // A box beside a pocket or chamber takes matching balls through its side wall. One out of reach
        // reports the column step that rolls it closer.
        internal bool TryCollectSideways(BallState ball, out int step)
        {
            int offset = SideOffset(ball);
            step = Math.Sign(offset);
            if (offset == 0 || Math.Abs(offset) > SideReachColumns) return false;
            Vector2Int macro = BallMicroGrid.ToMacro(ball.Cell + new Vector2Int(offset, 0));
            Collect(ball, grid.Board.GetBox(macro), 0f);
            return true;
        }

        private BoxController MouthBox(int x) => grid.Board.GetBox(BallMicroGrid.ToMacro(new Vector2Int(x, FirstBallRow(x) - 1)));

        private bool PullInto(BoxController box, int left, int right)
        {
            float delay = 0f;
            bool any = false;
            // Lowest rows first, so the pile barely shifts. Rows count up from each column's own floor.
            for (int dy = 0; dy < magnetReachRows && box.CurrentFill < box.Capacity; dy++)
                for (int x = left - magnetReachColumns; x <= right + magnetReachColumns && box.CurrentFill < box.Capacity; x++)
                {
                    int y = FirstBallRow(x) + dy;
                    if (y >= grid.Height) continue;
                    BallState ball = grid.Get(new Vector2Int(x, y));
                    if (ball == null || ball.Color != box.ActiveColor) continue;
                    // Never across a reservoir divider.
                    int target = Mathf.Clamp(x, left, right);
                    if (!grid.CanTravel(ball.Cell, new Vector2Int(target, FirstBallRow(target)))) continue;
                    Collect(ball, box, delay);
                    delay += MagnetStagger;
                    any = true;
                }
            return any;
        }

        public bool CanEnter(BallState ball, Vector2Int destination)
        {
            int first = FirstBallRow(ball.Cell);
            int row = ball.Cell.y - first;
            if (row < 0 || row >= collectionReachRows) return false;
            Vector2Int mouth = BallMicroGrid.ToMacro(destination);
            // A chamber empties only into the cells right under its own floor.
            if (ChamberRow(BallMicroGrid.ToMacro(ball.Cell)) >= 0)
            {
                if (mouth.y != first / LevelDefinition.MicroResolution - 1 || ChamberRow(mouth + Vector2Int.up) != first) return false;
            }
            // Only a column's mouth cell takes balls: a pocket ball never cuts the corner into
            // the box under the grid cell beside it.
            else if (destination.y >= 0 && destination.y / LevelDefinition.MicroResolution != FirstBallRow(destination.x) / LevelDefinition.MicroResolution - 1)
                return false;
            // Collection precedes the ball-area mask check: a box at the storage
            // boundary can accept balls, but an empty storage cell never can.
            BoxController box = grid.Board.GetBox(mouth);
            return box != null && box.CanCollect(ball.Color);
        }

        internal bool TryCollect(BallState ball, Vector2Int destination)
        {
            if (!CanEnter(ball, destination)) return false;
            Collect(ball, grid.Board.GetBox(BallMicroGrid.ToMacro(destination)), 0f);
            return true;
        }

        // Booster path: the ball flies straight into the box from anywhere in the pile.
        internal void Collect(BallState ball, BoxController box, float delay)
        {
            box.RecordCollection();
            grid.Remove(ball);
            fill.Collect(ball, box, delay);
            completion.Enqueue(box);
            box.NotifyCollection();
            OnBallCollected?.Invoke(ball, box);
        }
    }
}
