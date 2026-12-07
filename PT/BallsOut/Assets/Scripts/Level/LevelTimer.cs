using BallsOut;
using UnityEngine;

/// <summary>
/// Counts down the active level's time limit and fails the level when it runs out.
/// </summary>
public sealed class LevelTimer : SingletonMonoBehaviour<LevelTimer>
{
    public float RemainingSeconds { get; private set; }
    public bool HasTimeLimit { get; private set; }
    public bool IsFrozen => freezeRemaining > 0f;
    public float FreezeRemaining => freezeRemaining;
    /// <summary>Length of the current freeze, used to normalise <see cref="FreezeRemaining"/>.</summary>
    public float FreezeDuration { get; private set; }

    [Tooltip("Levels 1..N (displayed numbers) get the bonus time below.")]
    [SerializeField, Min(0)] private int earlyLevelCount = 25;
    [Tooltip("Seconds added to the time limit of the early levels.")]
    [SerializeField, Min(0f)] private float earlyLevelBonusSeconds = 30f;

    private bool running;
    private float freezeRemaining;
    // The clock only starts counting once the player drags the first box of the level.
    private bool firstMoveMade;
    private BoxMovementSystem watchedMovement;

    private void OnEnable()
    {
        GameEvents.OnLevelLoaded += HandleLevelLoaded;
        GameEvents.OnLevelStarted += HandleLevelStarted;
        GameEvents.OnLevelCompleted += HandleLevelEnded;
        GameEvents.OnLevelFailed += HandleLevelEnded;
        GameEvents.OnLevelRevived += HandleLevelRevived;
    }

    private void OnDisable()
    {
        GameEvents.OnLevelLoaded -= HandleLevelLoaded;
        GameEvents.OnLevelStarted -= HandleLevelStarted;
        GameEvents.OnLevelCompleted -= HandleLevelEnded;
        GameEvents.OnLevelFailed -= HandleLevelEnded;
        GameEvents.OnLevelRevived -= HandleLevelRevived;
        WatchMovement(null);
    }

    private void Update()
    {
        if (!running)
            return;

        LevelManager manager = LevelManager.Instance;
        if (manager == null || manager.State != LevelState.Playing)
        {
            running = false;
            return;
        }

        // Popups (e.g. booster shop) and the hard-level intro pause the clock.
        if (UIManager.Instance != null && UIManager.Instance.IsGameplayBlocked)
            return;

        // A running tutorial holds the clock so the player can learn without pressure.
        if (TutorialDirector.HoldsClock)
            return;

        // Wait for the first box swipe before the countdown begins.
        if (!firstMoveMade)
        {
            BallBoxLevelRuntime active = BallBoxLevelRuntime.Active;
            WatchMovement(active != null ? active.Movement : null);
            return;
        }

        if (freezeRemaining > 0f)
        {
            freezeRemaining -= Time.deltaTime;
            return;
        }

        RemainingSeconds = Mathf.Max(0f, RemainingSeconds - Time.deltaTime);
        if (RemainingSeconds > 0f)
            return;

        running = false;
        manager.FailLevel("out_of_time");
    }

    /// <summary>Pauses the countdown for the given duration (time-freeze booster).</summary>
    public void Freeze(float seconds)
    {
        if (seconds <= freezeRemaining)
            return;

        freezeRemaining = seconds;
        FreezeDuration = seconds;
    }

    public void AddTime(float seconds)
    {
        if (HasTimeLimit)
            RemainingSeconds = Mathf.Max(0f, RemainingSeconds + seconds);
    }

    private void HandleLevelLoaded(int levelIndex)
    {
        running = false;
        firstMoveMade = false;
        ResetToLimit();
    }

    private void HandleLevelStarted(int levelIndex)
    {
        ResetToLimit();
        firstMoveMade = false;
        running = HasTimeLimit;
    }

    private void HandleLevelEnded(int levelIndex)
    {
        running = false;
        freezeRemaining = 0f;
        WatchMovement(null);
    }

    private void WatchMovement(BoxMovementSystem movement)
    {
        if (watchedMovement == movement)
            return;

        if (watchedMovement != null)
            watchedMovement.OnDragBegan -= HandleFirstDrag;
        watchedMovement = movement;
        if (watchedMovement != null)
            watchedMovement.OnDragBegan += HandleFirstDrag;
    }

    private void HandleFirstDrag(BoxController box)
    {
        firstMoveMade = true;
        WatchMovement(null);
    }

    private void HandleLevelRevived(int levelIndex)
    {
        freezeRemaining = 0f;
        running = HasTimeLimit && RemainingSeconds > 0f;
    }

    private void ResetToLimit()
    {
        LevelData data = LevelManager.Instance != null ? LevelManager.Instance.CurrentLevelData : null;
        float limit = data != null ? data.TimeLimitSeconds : 0f;

        // The very first level is played without a clock.
        if (LevelManager.Instance != null && LevelManager.Instance.CurrentLevelIndex == 0)
            limit = 0f;

        // Early levels get extra time so new players are not rushed.
        if (limit > 0f && LevelManager.Instance != null
            && LevelManager.Instance.DisplayedLevelNumber <= earlyLevelCount)
            limit += earlyLevelBonusSeconds;

        HasTimeLimit = limit > 0f;
        RemainingSeconds = limit;
        freezeRemaining = 0f;
    }
}
