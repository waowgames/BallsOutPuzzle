using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fail popup. On a timed fail it offers to continue with extra time:
/// the very first revive is free, after that the player pays coins or watches a rewarded video.
/// A plain retry sits under the revive options. The revive buttons are cloned from the retry
/// button at runtime, so they share its look.
/// </summary>
public sealed class LevelFailPopup : UIPopup
{
    public static LevelFailPopup Instance { get; private set; }

    private const string FreeReviveUsedKey = "gift_free_revive";

    [SerializeField] private Button retryButton;

    [Header("Revive")]
    [SerializeField, Min(0)] private int reviveCost = 900;
    [SerializeField, Min(0f)] private float reviveBonusSeconds = 30f;
    [Tooltip("The first revive the player ever uses is free (once per install).")]
    [SerializeField] private bool firstReviveFree = true;
    [Tooltip("Offer a rewarded video as a second way to revive.")]
    [SerializeField] private bool offerAdRevive = true;

    [Header("Revive Art")]
    [Tooltip("Coin sprite on the paid revive button. Taken from the HUD coin when empty.")]
    [SerializeField] private Sprite coinSprite;
    [SerializeField] private Sprite videoIconSprite;
    [Tooltip("Button sprite of the watch-ad revive (orange).")]
    [SerializeField] private Sprite adButtonSprite;
    [Tooltip("Sprite for the retry button while a revive is offered, so revive stays the main action.")]
    [SerializeField] private Sprite retrySecondarySprite;

    [Header("Revive Labels")]
    [SerializeField] private string freeReviveLabel = "Free Revive";
    [SerializeField] private string adReviveLabel = "FREE";

    [Header("Revive Layout")]
    [Tooltip("How much taller the panel grows (downwards) to fit the retry button under the revive buttons.")]
    [SerializeField] private float panelExtraHeight = 210f;
    [SerializeField] private float reviveButtonWidth = 370f;
    [SerializeField] private float freeReviveButtonWidth = 560f;
    [SerializeField] private float reviveButtonGap = 34f;
    [Tooltip("Vertical distance from the revive buttons to the retry button below them.")]
    [SerializeField] private float retrySpacing = 200f;
    [SerializeField] private float retryScaleWithRevive = 0.85f;

    [Header("Description")]
    [SerializeField] private TMP_Text descriptionText;
    [Tooltip("Shown while a paid / ad revive is offered. {0} = bonus seconds.")]
    [SerializeField, TextArea] private string reviveDescription = "You ran out of time!\nContinue with <color=#FFD84D>+{0} seconds</color>?";
    [Tooltip("Shown while the free first revive is offered. {0} = bonus seconds.")]
    [SerializeField, TextArea] private string freeReviveDescription = "You ran out of time!\nGet <color=#FFD84D>+{0} seconds</color> for <color=#8CFF6E>FREE</color>!";

    private string defaultDescription;

    private ReviveOption coinOption;
    private ReviveOption adOption;

    private RectTransform panel;
    private RectTransform retryHolder;
    private Vector2 panelSize;
    private Vector2 panelPosition;
    private Vector2[] childPositions;
    private RectTransform[] originalChildren;
    private Vector2 retryPosition;
    private Vector3 retryScale;
    private Sprite retrySprite;
    private bool reviveLayoutApplied;
    private bool layoutCaptured;
    private bool busy;

    public override string PopupId => nameof(LevelFailPopup);

    private bool FreeReviveAvailable =>
        firstReviveFree && SaveService.Instance != null && !SaveService.Instance.IsTutorialDone(FreeReviveUsedKey);

    public static bool ShowIfAvailable()
    {
        LevelFailPopup popup = Instance != null
            ? Instance
            : FindFirstObjectByType<LevelFailPopup>(FindObjectsInactive.Include);

        if (popup == null)
            return false;

        if (!popup.gameObject.activeSelf)
            popup.gameObject.SetActive(true);

        popup.Show();
        return true;
    }

    protected override void Awake()
    {
        Instance = this;
        base.Awake();
        if (descriptionText != null)
            defaultDescription = descriptionText.text;
        BuildReviveButtons();
    }

    private void OnEnable()
    {
        GameEvents.OnLevelFailed += HandleLevelFailed;
        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged += HandleBalanceChanged;
        RewardedAds.StatusChanged += HandleAdStatusChanged;
    }

    private void OnDisable()
    {
        GameEvents.OnLevelFailed -= HandleLevelFailed;
        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged -= HandleBalanceChanged;
        RewardedAds.StatusChanged -= HandleAdStatusChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        coinOption?.StopPulse();
        adOption?.StopPulse();
    }

    protected override void OnShow()
    {
        transform.localScale = Vector3.one;
        busy = false;

        if (retryButton != null)
        {
            retryButton.onClick.RemoveListener(HandleRetryClicked);
            retryButton.onClick.AddListener(HandleRetryClicked);
        }

        coinOption?.Listen(HandleCoinReviveClicked);
        adOption?.Listen(HandleAdReviveClicked);

        RefreshRevive();
    }

    protected override void OnHide()
    {
        if (retryButton != null)
            retryButton.onClick.RemoveListener(HandleRetryClicked);
        coinOption?.Unlisten();
        adOption?.Unlisten();
        coinOption?.StopPulse();
        adOption?.StopPulse();
    }

    private void HandleRetryClicked()
    {
        if (busy)
            return;
        Hide();
        GameFlowController.Instance?.RetryCurrentLevel();
    }

    /// <summary>The green revive button: free the first time, coins after that.</summary>
    private void HandleCoinReviveClicked()
    {
        LevelManager manager = LevelManager.Instance;
        if (busy || manager == null || manager.State != LevelState.Failed)
            return;

        if (FreeReviveAvailable)
        {
            SaveService.Instance.MarkTutorialDone(FreeReviveUsedKey);
            LionEconomyAnalytics.RevivedFree();
            Revive(manager);
            return;
        }

        CurrencyWallet wallet = CurrencyWallet.Instance;
        if (wallet == null || !wallet.TrySpend(reviveCost))
        {
            GameHaptics.Warning();
            coinOption?.Shake();
            RefreshRevive();
            return;
        }

        LionEconomyAnalytics.Revived(reviveCost);
        Revive(manager);
    }

    private void HandleAdReviveClicked()
    {
        LevelManager manager = LevelManager.Instance;
        if (busy || manager == null || manager.State != LevelState.Failed)
            return;

        if (!RewardedAds.IsReady)
        {
            GameHaptics.Warning();
            adOption?.Shake();
            RefreshRevive();
            return;
        }

        busy = true;
        RefreshRevive();
        bool started = RewardedAds.TryShow(
            RewardedAds.PlacementRevive,
            LionEconomyAnalytics.ReviveAdReward(),
            onRewarded: () =>
            {
                LevelManager current = LevelManager.Instance;
                if (current == null || current.State != LevelState.Failed)
                    return;
                LionEconomyAnalytics.RevivedWithAd();
                Revive(current);
            },
            onFinished: () =>
            {
                busy = false;
                if (IsShowing)
                    RefreshRevive();
            });

        if (!started)
        {
            busy = false;
            RefreshRevive();
        }
    }

    private void Revive(LevelManager manager)
    {
        GameHaptics.Medium();
        Hide();
        manager.ReviveLevel(reviveBonusSeconds);
    }

    private void HandleLevelFailed(int levelIndex)
    {
        Show();
    }

    private void HandleBalanceChanged(int balance)
    {
        if (IsShowing)
            RefreshRevive();
    }

    private void HandleAdStatusChanged(bool ready)
    {
        if (IsShowing)
            RefreshRevive();
    }

    /// <summary>Revive only makes sense for a timed fail. Picks the free, or the coin + ad, layout.</summary>
    private void RefreshRevive()
    {
        if (coinOption == null)
            return;

        bool timed = LevelTimer.Instance != null && LevelTimer.Instance.HasTimeLimit;
        bool free = timed && FreeReviveAvailable;
        bool showAd = timed && !free && offerAdRevive && adOption != null;

        ApplyReviveLayout(timed);

        if (descriptionText != null)
        {
            int seconds = Mathf.RoundToInt(reviveBonusSeconds);
            descriptionText.text = !timed
                ? defaultDescription
                : string.Format(free ? freeReviveDescription : reviveDescription, seconds);
        }

        coinOption.SetVisible(timed);
        adOption?.SetVisible(showAd);
        if (!timed)
            return;

        float rowY = retryPosition.y + RowOffset();
        if (free)
        {
            coinOption.Place(new Vector2(0f, rowY), freeReviveButtonWidth);
            coinOption.SetContent(null, freeReviveLabel);
            coinOption.SetInteractable(!busy);
            coinOption.Pulse(true);
            return;
        }

        float half = (reviveButtonWidth + reviveButtonGap) * 0.5f;
        coinOption.Place(new Vector2(showAd ? -half : 0f, rowY), reviveButtonWidth);
        coinOption.SetContent(ResolveCoinSprite(), reviveCost.ToString());

        bool affordable = CurrencyWallet.Instance != null && CurrencyWallet.Instance.Balance >= reviveCost;
        coinOption.SetInteractable(!busy && affordable, affordable);
        coinOption.Pulse(false);

        if (!showAd)
            return;

        bool adReady = RewardedAds.IsReady;
        adOption.Place(new Vector2(half, rowY), reviveButtonWidth);
        adOption.SetContent(videoIconSprite, adReviveLabel);
        adOption.SetInteractable(!busy && adReady, adReady);
        adOption.Pulse(adReady && !busy);
    }

    private float RowOffset() => reviveLayoutApplied ? panelExtraHeight * 0.5f : 0f;

    private void BuildReviveButtons()
    {
        if (retryButton == null)
            return;

        // The retry button sits inside a frame holder; clone that holder so the revive buttons share its look.
        retryHolder = RetryHolder() as RectTransform;
        if (retryHolder == null)
            retryHolder = (RectTransform)retryButton.transform;
        CaptureLayout();

        coinOption = ReviveOption.Create(retryHolder, "Revive Coin Button", null, CloneLabelFrom());
        if (offerAdRevive)
            adOption = ReviveOption.Create(retryHolder, "Revive Ad Button", adButtonSprite, CloneLabelFrom());
    }

    private TMP_Text CloneLabelFrom() => retryButton.GetComponentInChildren<TMP_Text>(true);

    private Transform RetryHolder()
    {
        Transform parent = retryButton.transform.parent;
        return parent != null && parent.GetComponent<Button>() == null && parent != transform
            ? parent
            : retryButton.transform;
    }

    private void CaptureLayout()
    {
        if (layoutCaptured || retryHolder == null)
            return;
        layoutCaptured = true;

        retryPosition = retryHolder.anchoredPosition;
        retryScale = retryHolder.localScale;
        retrySprite = retryButton.targetGraphic is Image image ? image.sprite : null;

        panel = retryHolder.parent as RectTransform;
        if (panel == null || panel == transform)
        {
            panel = null;
            return;
        }

        panelSize = panel.sizeDelta;
        panelPosition = panel.anchoredPosition;
        originalChildren = new RectTransform[panel.childCount];
        childPositions = new Vector2[panel.childCount];
        for (int i = 0; i < panel.childCount; i++)
        {
            originalChildren[i] = panel.GetChild(i) as RectTransform;
            if (originalChildren[i] != null)
                childPositions[i] = originalChildren[i].anchoredPosition;
        }
    }

    /// <summary>
    /// With a revive on offer the panel grows downwards (its top and contents stay put) and the
    /// smaller retry button moves under the revive buttons. Without one, everything goes back.
    /// </summary>
    private void ApplyReviveLayout(bool offered)
    {
        if (!layoutCaptured || reviveLayoutApplied == offered)
            return;
        reviveLayoutApplied = offered;

        float half = offered ? panelExtraHeight * 0.5f : 0f;
        if (panel != null)
        {
            panel.sizeDelta = panelSize + new Vector2(0f, offered ? panelExtraHeight : 0f);
            panel.anchoredPosition = panelPosition - new Vector2(0f, half);

            // Children are centre-anchored, so shift them back up to keep them where they were.
            for (int i = 0; i < originalChildren.Length; i++)
            {
                if (originalChildren[i] != null && originalChildren[i] != retryHolder)
                    originalChildren[i].anchoredPosition = childPositions[i] + new Vector2(0f, half);
            }
        }

        retryHolder.anchoredPosition = offered
            ? retryPosition + new Vector2(0f, half - retrySpacing)
            : retryPosition;
        retryHolder.localScale = offered ? retryScale * retryScaleWithRevive : retryScale;

        if (retryButton.targetGraphic is Image retryImage)
        {
            Sprite sprite = offered && retrySecondarySprite != null ? retrySecondarySprite : retrySprite;
            if (sprite != null)
                retryImage.sprite = sprite;
        }
    }

    private Sprite ResolveCoinSprite()
    {
        if (coinSprite != null)
            return coinSprite;

        CurrencyDisplay hud = FindFirstObjectByType<CurrencyDisplay>(FindObjectsInactive.Include);
        Image hudCoin = hud != null && hud.Target != null ? hud.Target.GetComponent<Image>() : null;
        coinSprite = hudCoin != null ? hudCoin.sprite : null;
        return coinSprite;
    }

    /// <summary>One cloned revive button: frame holder, button, icon and label.</summary>
    private sealed class ReviveOption
    {
        private RectTransform holder;
        private Button button;
        private CanvasGroup group;
        private Image icon;
        private TMP_Text label;
        private UnityEngine.Events.UnityAction listener;
        private Tween pulse;
        private Vector3 baseScale;

        public static ReviveOption Create(RectTransform source, string name, Sprite buttonSprite, TMP_Text sourceLabel)
        {
            GameObject clone = Instantiate(source.gameObject, source.parent, false);
            clone.name = name;
            clone.transform.SetSiblingIndex(source.GetSiblingIndex());

            var option = new ReviveOption
            {
                holder = (RectTransform)clone.transform,
                button = clone.GetComponentInChildren<Button>(true),
                label = clone.GetComponentInChildren<TMP_Text>(true),
            };
            option.baseScale = option.holder.localScale;
            option.button.onClick.RemoveAllListeners();

            if (buttonSprite != null && option.button.targetGraphic is Image image)
                image.sprite = buttonSprite;

            option.group = clone.GetComponent<CanvasGroup>();
            if (option.group == null)
                option.group = clone.AddComponent<CanvasGroup>();

            if (option.label != null)
            {
                option.label.enableAutoSizing = true;
                option.label.fontSizeMax = sourceLabel != null ? sourceLabel.fontSize : option.label.fontSize;
                option.label.fontSizeMin = 36f;
                option.label.alignment = TextAlignmentOptions.Center;
                option.label.richText = true;
            }

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            var iconRect = (RectTransform)iconGo.transform;
            iconRect.SetParent(option.button.transform, false);
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.sizeDelta = new Vector2(100f, 100f);
            iconGo.layer = clone.layer;
            option.icon = iconGo.GetComponent<Image>();
            option.icon.preserveAspect = true;
            option.icon.raycastTarget = false;

            clone.SetActive(false);
            return option;
        }

        public void Listen(UnityEngine.Events.UnityAction action)
        {
            Unlisten();
            listener = action;
            button.onClick.AddListener(listener);
        }

        public void Unlisten()
        {
            if (listener != null)
                button.onClick.RemoveListener(listener);
            listener = null;
        }

        public void SetVisible(bool visible)
        {
            if (holder.gameObject.activeSelf != visible)
                holder.gameObject.SetActive(visible);
            if (!visible)
                StopPulse();
        }

        public void Place(Vector2 position, float width)
        {
            holder.anchoredPosition = position;
            holder.sizeDelta = new Vector2(width, holder.sizeDelta.y);
        }

        /// <summary>Icon on the left and the text beside it, or the text alone, centred.</summary>
        public void SetContent(Sprite iconSprite, string text)
        {
            bool hasIcon = iconSprite != null;
            icon.gameObject.SetActive(hasIcon);
            if (hasIcon)
                icon.sprite = iconSprite;

            if (label == null)
                return;

            label.text = text;
            float width = holder.sizeDelta.x;
            RectTransform labelRect = label.rectTransform;
            labelRect.anchorMin = labelRect.anchorMax = new Vector2(0.5f, 0.5f);
            if (hasIcon)
            {
                const float iconSize = 104f;
                float textWidth = width - iconSize - 90f;
                float left = -(iconSize + 14f + textWidth) * 0.5f;
                ((RectTransform)icon.transform).anchoredPosition = new Vector2(left + iconSize * 0.5f, 10f);
                ((RectTransform)icon.transform).sizeDelta = new Vector2(iconSize, iconSize);
                labelRect.sizeDelta = new Vector2(textWidth, 130f);
                labelRect.anchoredPosition = new Vector2(left + iconSize + 14f + textWidth * 0.5f, 12f);
            }
            else
            {
                labelRect.sizeDelta = new Vector2(width - 70f, 130f);
                labelRect.anchoredPosition = new Vector2(0f, 12f);
            }
        }

        /// <summary>A button that can't be used right now is dimmed; it stays clickable when <paramref name="available"/> so it can shake.</summary>
        public void SetInteractable(bool interactable, bool available = true)
        {
            button.interactable = interactable || !available;
            group.alpha = available ? 1f : 0.5f;
        }

        public void Pulse(bool on)
        {
            if (!on)
            {
                StopPulse();
                return;
            }

            if (pulse != null && pulse.IsActive())
                return;

            holder.localScale = baseScale;
            pulse = holder.DOScale(baseScale * 1.06f, 0.55f)
                .SetEase(Ease.InOutSine)
                .SetLoops(-1, LoopType.Yoyo)
                .SetUpdate(true)
                .SetLink(holder.gameObject);
        }

        public void StopPulse()
        {
            pulse?.Kill();
            pulse = null;
            if (holder != null)
                holder.localScale = baseScale;
        }

        public void Shake()
        {
            StopPulse();
            holder.DOKill();
            holder.localScale = baseScale;
            holder.DOPunchPosition(Vector3.right * 18f, 0.3f, 12).SetUpdate(true);
        }
    }
}
