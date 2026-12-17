using System;
using System.Collections;
using System.Collections.Generic;
using BallsOut;
using UnityEngine;

/// <summary>
/// Runs the in-game tutorials. Boots itself (Resources/TutorialConfig) and watches for a level
/// being played, then walks through whatever the player has not learned yet:
///   1. First level: one guided drag of a box under matching balls, then just the hand
///      sliding a second box upward (no shade, no text).
///   2. The first time a mechanic appears: arrow boxes, two-layer boxes, ice, locks, chains,
///      stones, feeder tubes, the conveyor and the timer - a quick card that moves on by itself.
///   3. The level a booster unlocks: one free use, and its button spotlit for a moment.
/// Only the first-level drag waits for the player; every other step shows for
/// <see cref="TutorialConfig.autoAdvanceSeconds"/> and goes, with no tap to continue.
/// </summary>
public sealed class TutorialDirector : MonoBehaviour
{
    private const string FirstLevelId = "core_first_level";
    private const string BoosterPrefix = "booster_";
    private const string BoosterGiftPrefix = "booster_gift_";

    private static TutorialDirector instance;

    /// <summary>True while a tutorial step is on screen; the level timer waits meanwhile.</summary>
    public static bool HoldsClock => instance != null && instance.holding;

    private TutorialConfig config;
    private TutorialOverlay overlay;
    private BallBoxLevelRuntime runtime;
    private BoardGrid board;
    private Coroutine flow;
    private bool holding;
    private readonly List<Action> cleanups = new List<Action>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        BoardDragInput.DragGate = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var config = Resources.Load<TutorialConfig>(TutorialConfig.ResourcePath);
        if (config == null || !config.tutorialsEnabled) return;
        var go = new GameObject("Tutorial Director");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<TutorialDirector>();
        instance.config = config;
    }

    private void OnDisable() => Abort();

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // ---------------- Level watch ----------------

    private void Update()
    {
        LevelManager manager = LevelManager.Instance;
        BallBoxLevelRuntime active = BallBoxLevelRuntime.Active;
        bool playing = manager != null && manager.State == LevelState.Playing &&
                       active != null && active.Board != null && !active.HasWon;
        bool sameLevel = active == runtime && active != null && active.Board == board;

        if (flow != null && (!playing || !sameLevel))
            Abort();

        if (flow == null && playing && !sameLevel)
        {
            runtime = active;
            board = active.Board;
            flow = StartCoroutine(RunLevel());
        }
    }

    private void Abort()
    {
        if (flow != null) StopCoroutine(flow);
        flow = null;
        runtime = null;
        board = null;
        EndTutorial(immediate: true);
    }

    private IEnumerator RunLevel()
    {
        yield return WaitUntilCalm(config.startDelay);
        int level = LevelManager.Instance != null ? LevelManager.Instance.DisplayedLevel1Based : 1;

        if (level == 1 && !IsDone(FirstLevelId))
            yield return FirstLevel();

        yield return MechanicIntros();

        // Newly unlocked boosters: a quick look at the button, nothing to press.
        foreach (BoosterInfo booster in BoosterUIManager.GetBoosters())
        {
            if (booster.Button == null || !booster.Button.gameObject.activeInHierarchy) continue;
            if (level < booster.UnlockLevel || IsDone(BoosterPrefix + booster.Id)) continue;
            yield return WaitUntilCalm(0f);
            yield return BoosterTutorial(booster);
        }
        flow = null;
    }

    // ---------------- First level ----------------

    private IEnumerator FirstLevel()
    {
        BeginTutorial();
        BoxController placed = null;
        int attempts = 0;
        while (placed == null && attempts++ < 12)
        {
            TutorialMovePlan plan = TutorialBoard.PlanMove(runtime);
            if (plan == null) break;
            yield return DragStep(plan, box => placed = box);
        }

        if (placed == null)
        {
            // No legal move to demonstrate: explain in words.
            yield return InfoStep(config.dragText, null);
        }
        else
        {
            // Second box: only the hand, showing it slides up under the balls.
            yield return Wait(0.5f);
            BoxController second = null;
            attempts = 0;
            while (second == null && attempts++ < 6)
            {
                TutorialMovePlan plan = TutorialBoard.PlanMove(runtime, placed, upwardOnly: true)
                                        ?? TutorialBoard.PlanMove(runtime, placed);
                if (plan == null || !plan.Moves) break;
                yield return DragStep(plan, box => second = box, handOnly: true);
            }
        }

        MarkDone(FirstLevelId);
        LionMissionAnalytics.TutorialStep();
        EndTutorial();
    }

    private IEnumerator DragStep(TutorialMovePlan plan, Action<BoxController> onPlaced, bool handOnly = false)
    {
        BoxController box = plan.Box;
        BoardDragInput.DragGate = candidate => candidate == box;
        overlay.SetDim(handOnly ? 0f : 1f);
        overlay.PassThroughHoles = false;
        if (handOnly)
        {
            overlay.SetHoles();
            overlay.Hand.PlayDrag(() => TutorialBoard.ScreenPath(board, plan));
        }
        else if (plan.Moves)
        {
            Vector2Int target = plan.Target;
            overlay.SetHoles(
                new TutorialHole(() => TutorialBoard.BoxRect(box)),
                new TutorialHole(() => TutorialBoard.DropZoneRect(board, box, target)));
            overlay.Hand.PlayDrag(() => TutorialBoard.ScreenPath(board, plan));
        }
        else
        {
            overlay.SetHoles(new TutorialHole(() => TutorialBoard.DropZoneRect(board, box, box.Origin)));
            overlay.Hand.PlayTap(() => TutorialBoard.BoxPoint(box));
        }
        overlay.SetText(handOnly ? null : config.dragText);
        overlay.ShowContinue(false);
        GameHaptics.Light();

        bool began = false, ended = false;
        BoxMovementSystem movement = runtime.Movement;
        Action<BoxController> onBegan = b => { if (b == box) began = true; };
        Action<BoxController> onEnded = b => { if (b == box) ended = true; };
        movement.OnDragBegan += onBegan;
        movement.OnDragEnded += onEnded;
        cleanups.Add(() =>
        {
            movement.OnDragBegan -= onBegan;
            movement.OnDragEnded -= onEnded;
        });

        bool handHidden = false;
        while (!ended)
        {
            // The player took over: the demo hand steps aside while they drag.
            if (began && !handHidden)
            {
                overlay.Hand.Stop();
                handHidden = true;
            }
            yield return null;
        }
        RunCleanups();

        if (!plan.Moves || TutorialBoard.Score(runtime, box, box.Origin) > 0)
        {
            GameHaptics.Medium();
            onPlaced(box);
        }
        else
        {
            // Dropped somewhere balls cannot reach: show the move again from where it is now.
            GameHaptics.Warning();
            yield return Wait(0.25f);
        }
    }

    // ---------------- Mechanics ----------------

    private IEnumerator MechanicIntros()
    {
        var intros = new List<(string id, string text, TutorialHole[] holes)>();
        IReadOnlyList<BoxController> boxes = runtime.Boxes;

        BoxController axis = FindBox(b => b.MoveAxis != BoxMoveAxis.Free);
        if (axis != null) intros.Add(("mech_axis", config.axisText, BoxHoles(axis)));

        BoxController inner = FindBox(b => b.HasInnerLayer);
        if (inner != null) intros.Add(("mech_inner", config.innerLayerText, BoxHoles(inner)));

        BoxController frozen = FindBox(b => b.IsFrozen);
        if (frozen != null) intros.Add(("mech_ice", config.iceText, BoxHoles(frozen)));

        BoxController locked = FindBox(b => b.IsLocked);
        if (locked != null)
        {
            var lockBoxes = new List<BoxController> { locked };
            foreach (BoxController box in boxes)
                if (box != null && !box.IsRemoved && box.KeyId != null && box.KeyId == locked.LockId && lockBoxes.Count < 4)
                    lockBoxes.Add(box);
            intros.Add(("mech_lock", config.lockText, BoxHoles(lockBoxes.ToArray())));
        }

        BoxController chained = FindBox(b => b.ChainPartner != null);
        if (chained != null) intros.Add(("mech_chain", config.chainText, BoxHoles(chained, chained.ChainPartner)));

        if (runtime.Obstacles != null && runtime.Obstacles.Obstacles.Count > 0)
        {
            var holes = new List<TutorialHole>();
            foreach (BoardObstacle obstacle in runtime.Obstacles.Obstacles)
            {
                if (obstacle.IsCleared || holes.Count == 4) continue;
                RectInt area = obstacle.Area;
                holes.Add(new TutorialHole(() => TutorialBoard.CellsRect(board, area), padding: 12f));
            }
            if (holes.Count > 0) intros.Add(("mech_obstacle", config.obstacleText, holes.ToArray()));
        }

        LevelDefinition level = board.Definition;
        if (level.HasFeeders)
            intros.Add(("mech_feeder", config.feederText, new[] { new TutorialHole(() => TutorialBoard.TopRect(board)) }));
        if (level.HasConveyor)
            intros.Add(("mech_conveyor", config.conveyorText, new[] { new TutorialHole(() => TutorialBoard.TopRect(board)) }));

        LevelTimerDisplay timerDisplay = FindAnyObjectByType<LevelTimerDisplay>();
        if (LevelTimer.Instance != null && LevelTimer.Instance.HasTimeLimit && timerDisplay != null &&
            timerDisplay.gameObject.activeInHierarchy)
        {
            var rect = (RectTransform)timerDisplay.transform;
            intros.Add(("mech_timer", config.timerText, new[] { new TutorialHole(() => TutorialBoard.UIRect(rect), padding: 16f) }));
        }

        intros.RemoveAll(intro => IsDone(intro.id));
        if (intros.Count == 0) yield break;

        BeginTutorial();
        BoardDragInput.DragGate = _ => false;
        foreach (var intro in intros)
        {
            yield return InfoStep(intro.text, null, intro.holes);
            MarkDone(intro.id);
            LionMissionAnalytics.TutorialStep();
        }
        EndTutorial();
    }

    private BoxController FindBox(Predicate<BoxController> match)
    {
        foreach (BoxController box in runtime.Boxes)
            if (box != null && !box.IsRemoved && !box.IsCompleting && match(box)) return box;
        return null;
    }

    private static TutorialHole[] BoxHoles(params BoxController[] boxes)
    {
        var holes = new List<TutorialHole>();
        foreach (BoxController box in boxes)
        {
            if (box == null) continue;
            BoxController captured = box;
            holes.Add(new TutorialHole(() => TutorialBoard.BoxRect(captured)));
        }
        return holes.ToArray();
    }

    // ---------------- Boosters ----------------

    private IEnumerator BoosterTutorial(BoosterInfo booster)
    {
        // The first gift is handed out once; if the intro was cut short and the gift was already
        // spent, one more is topped up so the lesson can still be played.
        int giftAmount = Mathf.Max(1, config.boosterGiftAmount);
        if (!IsDone(BoosterGiftPrefix + booster.Id))
        {
            BoosterUIManager.GrantFree(booster.Id, giftAmount);
            MarkDone(BoosterGiftPrefix + booster.Id);
        }
        else if (SaveService.Instance != null && SaveService.Instance.GetBoosterCount(booster.Id) <= 0)
        {
            BoosterUIManager.GrantFree(booster.Id, 1);
        }

        BeginTutorial();
        BoardDragInput.DragGate = _ => false;
        var button = (RectTransform)booster.Button.transform;
        string name = string.IsNullOrEmpty(booster.DisplayName) ? booster.Id : booster.DisplayName;
        string text = string.Format(config.boosterUnlockText, name, booster.Description, giftAmount);
        yield return InfoStep(text, booster.Icon,
            new TutorialHole(() => TutorialBoard.UIRect(button), circle: true, padding: 8f));
        MarkDone(BoosterPrefix + booster.Id);
        LionMissionAnalytics.TutorialStep();
        EndTutorial();
    }

    // ---------------- Steps ----------------

    private IEnumerator InfoStep(string text, Sprite icon, params TutorialHole[] holes)
    {
        overlay.SetDim(1f);
        overlay.PassThroughHoles = false;
        overlay.SetHoles(holes);
        overlay.SetText(text, icon);
        overlay.Hand.Stop();
        overlay.ShowContinue(false);
        GameHaptics.Light();
        yield return Wait(config.autoAdvanceSeconds);
    }

    private void BeginTutorial()
    {
        if (overlay == null)
        {
            overlay = TutorialOverlay.Create(config, transform);
        }
        holding = true;
        BoardDragInput.DragGate = _ => false;
        runtime?.Movement?.Cancel();
        overlay.Show();
    }

    private void EndTutorial(bool immediate = false)
    {
        RunCleanups();
        holding = false;
        BoardDragInput.DragGate = null;
        if (overlay != null) overlay.Hide(immediate);
    }

    private void RunCleanups()
    {
        foreach (Action cleanup in cleanups) cleanup();
        cleanups.Clear();
    }

    // Waits out popups, the hard-level intro and booster picking, then a short breath.
    private IEnumerator WaitUntilCalm(float delay)
    {
        do
        {
            while (UIManager.Instance != null && UIManager.Instance.IsGameplayBlocked ||
                   BoosterTargetingUI.Instance != null && BoosterTargetingUI.Instance.IsPicking ||
                   runtime != null && runtime.Movement != null && runtime.Movement.IsDragging)
                yield return null;
            if (delay > 0f) yield return Wait(delay);
        } while (UIManager.Instance != null && UIManager.Instance.IsGameplayBlocked);
    }

    private static IEnumerator Wait(float seconds)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    // ---------------- Save ----------------

    private static bool IsDone(string id) => SaveService.Instance != null && SaveService.Instance.IsTutorialDone(id);

    private static void MarkDone(string id) => SaveService.Instance?.MarkTutorialDone(id);
}
