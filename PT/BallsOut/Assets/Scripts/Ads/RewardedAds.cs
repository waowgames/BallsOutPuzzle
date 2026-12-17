using System;
using LionStudios.Suite.Ads;
using UnityEngine;
using Reward = LionStudios.Suite.Analytics.Reward;

/// <summary>
/// Thin wrapper over Lion Ads rewarded videos. The reward callback fires at most once per show.
/// In the Editor, when Lion Ads has no ad loaded, the ad is simulated so the flow can be tested.
/// </summary>
public static class RewardedAds
{
    public const string PlacementRevive = "revive";
    public const string PlacementBooster = "booster";

    /// <summary>Raised whenever an ad becomes ready or stops being ready.</summary>
    public static event Action<bool> StatusChanged;

    private static bool subscribed;
    private static bool showing;

    public static bool IsShowing => showing;

    public static bool IsReady
    {
        get
        {
            EnsureSubscribed();
#if UNITY_EDITOR
            // No real ads in the Editor: a missing one is simulated so the flow can be tested.
            return true;
#else
            return LionAds.IsRewardedReady;
#endif
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        StatusChanged = null;
        subscribed = false;
        showing = false;
    }

    /// <summary>
    /// Shows a rewarded video. <paramref name="onRewarded"/> runs once if the player earned the reward,
    /// <paramref name="onFinished"/> runs once when the ad is over (rewarded or not) or could not be shown.
    /// </summary>
    public static bool TryShow(string placement, Reward reward, Action onRewarded, Action onFinished = null)
    {
        EnsureSubscribed();
        if (showing)
            return false;

        bool rewarded = false;
        bool finished = false;

        void Rewarded()
        {
            if (rewarded)
                return;
            rewarded = true;
            onRewarded?.Invoke();
        }

        void Finished()
        {
            if (finished)
                return;
            finished = true;
            showing = false;
            onFinished?.Invoke();
        }

#if UNITY_EDITOR
        if (!LionAds.IsRewardedReady)
        {
            Debug.Log($"[RewardedAds] Editor: simulated rewarded ad for '{placement}'.");
            Rewarded();
            Finished();
            return true;
        }
#endif

        showing = true;
        bool shown = LionAds.TryShowRewarded(placement, Rewarded, Finished, reward);
        if (!shown)
            Finished();
        return shown;
    }

    private static void EnsureSubscribed()
    {
        if (subscribed)
            return;
        subscribed = true;
        LionAds.OnRewardedStatusChanged += ready => StatusChanged?.Invoke(ready);
    }
}
