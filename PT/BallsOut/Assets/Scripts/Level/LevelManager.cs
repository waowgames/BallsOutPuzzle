using UnityEngine;

/// <summary>
/// Owns the generic level lifecycle and saved progression.
/// Game-specific systems decide when to complete or fail a level.
/// </summary>
public sealed class LevelManager : SingletonMonoBehaviour<LevelManager>
{
    [SerializeField] private LevelConfig config;

    public int CurrentLevelIndex { get; private set; }
    public int DisplayedLevelNumber => CurrentLevelIndex + 1;
    public int DisplayedLevel1Based => Mathf.Max(1, DisplayedLevelNumber);
    public int CurrentAttempt { get; private set; }
    public LevelData CurrentLevelData { get; private set; }
    public LevelDifficulty CurrentDifficulty => CurrentLevelData != null
        ? CurrentLevelData.Difficulty
        : LevelDifficulty.Normal;
    public LevelState State { get; private set; } = LevelState.Uninitialized;

    protected override void Awake()
    {
        base.Awake();
        CurrentLevelIndex = SaveService.Instance != null
            ? SaveService.Instance.CurrentLevelIndex
            : 0;
    }

    private void Start()
    {
        EnsureCurrentLevelLoaded();
    }

    public void EnsureCurrentLevelLoaded()
    {
        if (State == LevelState.Uninitialized)
            LoadLevel(CurrentLevelIndex);
    }

    public void LoadLevel(int index)
    {
        LoadLevel(index, resetAttempt: true);
    }

    private void LoadLevel(int index, bool resetAttempt)
    {
        if (State == LevelState.Playing)
            LionMissionAnalytics.Abandon();
        CurrentLevelIndex = Mathf.Max(0, index);
        if (resetAttempt)
            CurrentAttempt = 0;

        CurrentLevelData = config != null ? config.GetLevel(CurrentLevelIndex) : null;
        State = LevelState.Loaded;

        SaveProgress();
        GameEvents.RaiseLevelLoaded(CurrentLevelIndex);
    }

    public void StartLevel()
    {
        EnsureCurrentLevelLoaded();

        if (State != LevelState.Loaded)
            return;

        CurrentAttempt++;
        State = LevelState.Playing;
        LionMissionAnalytics.Begin(DisplayedLevel1Based);
        GameEvents.RaiseLevelStarted(CurrentLevelIndex);
    }

    public void CompleteLevel()
    {
        if (State != LevelState.Playing)
            return;

        int completedLevelIndex = CurrentLevelIndex;
        State = LevelState.Completed;
        LionMissionAnalytics.Complete();
        CurrentLevelIndex++;

        SaveProgress();
        GameEvents.RaiseLevelCompleted(completedLevelIndex);
    }

    public void FailLevel() => FailLevel("unknown");

    public void FailLevel(string reason)
    {
        if (State != LevelState.Playing)
            return;

        int failedLevelIndex = CurrentLevelIndex;
        State = LevelState.Failed;
        LionMissionAnalytics.Fail(reason);

        GameEvents.RaiseLevelFailed(failedLevelIndex);
        LevelFailPopup.ShowIfAvailable();
    }

    /// <summary>
    /// Continues a failed level from where it stopped (paid revive). The timer gets
    /// <paramref name="bonusSeconds"/> back before play resumes.
    /// </summary>
    public bool ReviveLevel(float bonusSeconds)
    {
        if (State != LevelState.Failed)
            return false;

        LevelTimer.Instance?.AddTime(bonusSeconds);
        State = LevelState.Playing;
        LionMissionAnalytics.Revive();
        GameEvents.RaiseLevelRevived(CurrentLevelIndex);
        return true;
    }

    /// <summary>Restarts the current level after a fail, or mid-play from the HUD retry button.</summary>
    public void RetryLevel()
    {
        if (State != LevelState.Failed && State != LevelState.Playing)
            return;

        int retryLevelIndex = CurrentLevelIndex;
        GameEvents.RaiseLevelRetried(retryLevelIndex);
        LoadLevel(retryLevelIndex, resetAttempt: false);
        StartLevel();
    }

    public int CurrentLoopCount => config != null
        ? config.GetLoopCount(CurrentLevelIndex)
        : 0;

    private void SaveProgress()
    {
        SaveService.Instance?.SetCurrentLevelIndex(CurrentLevelIndex);
    }

    private void OnApplicationQuit()
    {
        if (Instance == this) LionMissionAnalytics.Abandon();
    }

    protected override void OnDestroy()
    {
        if (Instance == this) LionMissionAnalytics.Abandon();
        base.OnDestroy();
    }
}
