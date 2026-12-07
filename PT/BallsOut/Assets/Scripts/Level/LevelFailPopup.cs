using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fail popup. Offers a paid revive (coins for extra time) and a plain retry.
/// If no revive button is wired in the prefab, one is cloned from the retry button at runtime.
/// </summary>
public sealed class LevelFailPopup : UIPopup
{
    public static LevelFailPopup Instance { get; private set; }

    [SerializeField] private Button retryButton;

    [Header("Revive")]
    [SerializeField, Min(0)] private int reviveCost = 900;
    [SerializeField, Min(0f)] private float reviveBonusSeconds = 30f;
    [Tooltip("Optional. Left empty, a revive button is cloned from the retry button.")]
    [SerializeField] private Button reviveButton;
    [Tooltip("Optional label on the revive button. Found automatically on a cloned button.")]
    [SerializeField] private TMP_Text reviveLabel;
    [Tooltip("Optional coin sprite for the cloned button. Taken from the HUD coin when empty.")]
    [SerializeField] private Sprite coinSprite;
    [Tooltip("How much taller the panel grows (downwards) to fit the retry button under the revive button.")]
    [SerializeField] private float panelExtraHeight = 200f;
    [Tooltip("Vertical distance from the revive button to the retry button below it.")]
    [SerializeField] private float retrySpacing = 185f;
    [SerializeField] private float retryScaleWithRevive = 0.85f;
    [Tooltip("Sprite for the retry button while the revive is offered, so revive stays the main action.")]
    [SerializeField] private Sprite retrySecondarySprite;

    [Header("Description")]
    [SerializeField] private TMP_Text descriptionText;
    [Tooltip("Shown while revive is offered. {0} = bonus seconds.")]
    [SerializeField, TextArea] private string reviveDescription = "You ran out of time!\nRevive for +{0} seconds?";

    private string defaultDescription;

    private CanvasGroup reviveGroup;

    public override string PopupId => nameof(LevelFailPopup);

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
        EnsureReviveButton();
    }

    private void OnEnable()
    {
        GameEvents.OnLevelFailed += HandleLevelFailed;
        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged += HandleBalanceChanged;
    }

    private void OnDisable()
    {
        GameEvents.OnLevelFailed -= HandleLevelFailed;
        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged -= HandleBalanceChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    protected override void OnShow()
    {
        transform.localScale = Vector3.one;

        if (retryButton != null)
        {
            retryButton.onClick.RemoveListener(HandleRetryClicked);
            retryButton.onClick.AddListener(HandleRetryClicked);
        }

        if (reviveButton != null)
        {
            reviveButton.onClick.RemoveListener(HandleReviveClicked);
            reviveButton.onClick.AddListener(HandleReviveClicked);
        }

        RefreshRevive();
    }

    protected override void OnHide()
    {
        if (retryButton != null)
            retryButton.onClick.RemoveListener(HandleRetryClicked);
        if (reviveButton != null)
            reviveButton.onClick.RemoveListener(HandleReviveClicked);
    }

    private void HandleRetryClicked()
    {
        Hide();
        GameFlowController.Instance?.RetryCurrentLevel();
    }

    private void HandleReviveClicked()
    {
        LevelManager manager = LevelManager.Instance;
        CurrencyWallet wallet = CurrencyWallet.Instance;
        if (manager == null || wallet == null || manager.State != LevelState.Failed)
            return;

        if (!wallet.TrySpend(reviveCost))
        {
            RefreshRevive();
            return;
        }

        LionEconomyAnalytics.Revived(reviveCost);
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

    /// <summary>Revive only makes sense for a timed fail; it is greyed out when the player can't afford it.</summary>
    private void RefreshRevive()
    {
        if (reviveButton == null)
            return;

        bool timed = LevelTimer.Instance != null && LevelTimer.Instance.HasTimeLimit;
        reviveButton.gameObject.SetActive(timed);

        if (descriptionText != null)
        {
            descriptionText.text = timed
                ? string.Format(reviveDescription, Mathf.RoundToInt(reviveBonusSeconds))
                : defaultDescription;
        }

        if (!timed)
            return;

        bool affordable = CurrencyWallet.Instance != null && CurrencyWallet.Instance.Balance >= reviveCost;
        reviveButton.interactable = affordable;
        if (reviveGroup != null)
            reviveGroup.alpha = affordable ? 1f : 0.5f;

        if (reviveLabel != null)
            reviveLabel.SetText("Revive  {0}", reviveCost);
    }

    private void EnsureReviveButton()
    {
        if (reviveButton != null || retryButton == null)
            return;

        // Clone the retry button's outer holder so the revive button shares its look.
        Transform holder = retryButton.transform.parent != null &&
                           retryButton.transform.parent.GetComponent<Button>() == null &&
                           retryButton.transform.parent != transform
            ? retryButton.transform.parent
            : retryButton.transform;

        GameObject clone = Instantiate(holder.gameObject, holder.parent, false);
        clone.name = "Revive Button";
        clone.transform.SetSiblingIndex(holder.GetSiblingIndex() + 1);

        reviveButton = clone.GetComponentInChildren<Button>(true);
        reviveButton.onClick.RemoveAllListeners();
        reviveLabel = clone.GetComponentInChildren<TMP_Text>(true);
        if (reviveLabel != null)
        {
            reviveLabel.fontSizeMax = reviveLabel.fontSize;
            reviveLabel.fontSizeMin = 36f;
            reviveLabel.enableAutoSizing = true;
        }
        reviveGroup = clone.GetComponent<CanvasGroup>();
        if (reviveGroup == null)
            reviveGroup = clone.AddComponent<CanvasGroup>();

        AddCoinIcon(reviveButton.transform as RectTransform);

        LayoutWithRevive(holder as RectTransform);
    }

    /// <summary>
    /// Grows the panel downwards (its top and contents stay put) and stacks the smaller
    /// retry button under the revive button, inside the panel.
    /// </summary>
    private void LayoutWithRevive(RectTransform retryHolder)
    {
        if (retryHolder == null)
            return;

        if (retryHolder.parent is RectTransform panel && panel != transform)
        {
            float half = panelExtraHeight * 0.5f;
            panel.sizeDelta += new Vector2(0f, panelExtraHeight);
            panel.anchoredPosition -= new Vector2(0f, half);

            // Children are centre-anchored, so shift them back up to keep them where they were.
            for (int i = 0; i < panel.childCount; i++)
            {
                if (panel.GetChild(i) is RectTransform child)
                    child.anchoredPosition += new Vector2(0f, half);
            }
        }

        retryHolder.anchoredPosition -= new Vector2(0f, retrySpacing);
        retryHolder.localScale *= retryScaleWithRevive;

        if (retrySecondarySprite != null && retryButton.targetGraphic is Image retryImage)
            retryImage.sprite = retrySecondarySprite;
    }

    private void AddCoinIcon(RectTransform buttonRect)
    {
        if (buttonRect == null)
            return;

        Sprite sprite = coinSprite;
        if (sprite == null)
        {
            CurrencyDisplay hud = FindFirstObjectByType<CurrencyDisplay>(FindObjectsInactive.Include);
            Image hudCoin = hud != null && hud.Target != null ? hud.Target.GetComponent<Image>() : null;
            sprite = hudCoin != null ? hudCoin.sprite : null;
        }

        if (sprite == null)
            return;

        var icon = new GameObject("Coin Icon", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)icon.transform;
        rect.SetParent(buttonRect, false);
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.sizeDelta = new Vector2(80f, 80f);
        rect.anchoredPosition = new Vector2(-28f, 8f);

        var image = icon.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;

        // Leave room on the right of the label for the coin.
        if (reviveLabel != null)
        {
            RectTransform labelRect = reviveLabel.rectTransform;
            labelRect.offsetMax += new Vector2(-120f, 0f);
        }
    }
}
