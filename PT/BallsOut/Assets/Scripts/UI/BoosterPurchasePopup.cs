using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>What a booster purchase popup offers: shown when the player has none left.</summary>
public readonly struct BoosterOffer
{
    public readonly string Title;
    public readonly string Description;
    public readonly Sprite Icon;
    public readonly int Amount;
    public readonly int Price;
    public readonly string BoosterId;
    /// <summary>How many a rewarded video gives; 0 hides the watch-ad option.</summary>
    public readonly int AdAmount;

    public BoosterOffer(string title, string description, Sprite icon, int amount, int price,
        string boosterId = null, int adAmount = 0)
    {
        Title = title;
        Description = description;
        Icon = icon;
        Amount = amount;
        Price = price;
        BoosterId = boosterId;
        AdAmount = adAmount;
    }
}

/// <summary>
/// Shared "get booster" popup: buy a pack with coins, or watch a rewarded video for a single one.
/// The watch-ad button is cloned from the buy button at runtime so both share the same look.
/// </summary>
public sealed class BoosterPurchasePopup : UIPopup
{
    public static BoosterPurchasePopup Instance { get; private set; }

    [SerializeField] private RectTransform panel;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text descriptionText;
    [SerializeField] private TMP_Text amountText;
    [SerializeField] private TMP_Text priceText;
    [SerializeField] private Image iconImage;
    [SerializeField] private Button buyButton;
    [SerializeField] private Button closeButton;

    [Header("Watch Ad")]
    [Tooltip("Button sprite of the watch-ad option (orange).")]
    [SerializeField] private Sprite adButtonSprite;
    [SerializeField] private Sprite videoIconSprite;
    [Tooltip("Small count badge drawn on the top-right corner of both buttons.")]
    [SerializeField] private Sprite badgeSprite;
    [SerializeField] private string adLabel = "FREE";

    [Header("Layout")]
    [SerializeField] private float buttonWidth = 370f;
    [SerializeField] private float buttonGap = 34f;
    [SerializeField] private float badgeSize = 84f;

    private BoosterOffer offer;
    private Func<bool> purchase;
    private Action<int> grantFromAd;

    private RectTransform buyRect;
    private Vector2 buyPosition;
    private Vector2 buySize;
    private RectTransform buyCoin;
    private Vector2 buyCoinPosition;
    private Vector2 buyPricePosition;
    private Vector2 buyPriceSize;
    private TMP_Text buyBadge;

    private Button adButton;
    private RectTransform adRect;
    private CanvasGroup adGroup;
    private TMP_Text adBadge;
    private Tween adPulse;
    private bool busy;

    public override string PopupId => nameof(BoosterPurchasePopup);

    /// <summary>Opens the popup. <paramref name="adGrant"/> receives the amount earned from a rewarded video.</summary>
    public static bool ShowIfAvailable(BoosterOffer offer, Func<bool> purchase, Action<int> adGrant = null)
    {
        BoosterPurchasePopup popup = Instance != null
            ? Instance
            : FindFirstObjectByType<BoosterPurchasePopup>(FindObjectsInactive.Include);

        if (popup == null)
            return false;

        if (!popup.gameObject.activeSelf)
            popup.gameObject.SetActive(true);

        popup.Open(offer, purchase, adGrant);
        return true;
    }

    protected override void Awake()
    {
        Instance = this;
        base.Awake();

        if (buyButton != null) buyButton.onClick.AddListener(HandleBuyClicked);
        if (closeButton != null) closeButton.onClick.AddListener(HandleCloseClicked);

        BuildAdButton();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged -= HandleBalanceChanged;
        RewardedAds.StatusChanged -= HandleAdStatusChanged;
        adPulse?.Kill();
    }

    public void Open(BoosterOffer boosterOffer, Func<bool> purchaseCallback, Action<int> adGrantCallback = null)
    {
        bool newImpression = !IsShowing || offer.BoosterId != boosterOffer.BoosterId;
        offer = boosterOffer;
        purchase = purchaseCallback;
        grantFromAd = adGrantCallback;
        busy = false;

        if (titleText != null) titleText.text = offer.Title;
        if (descriptionText != null) descriptionText.text = offer.Description;
        if (amountText != null) amountText.SetText("x{0}", offer.Amount);
        if (priceText != null) priceText.SetText("{0}", offer.Price);
        if (iconImage != null) iconImage.sprite = offer.Icon;
        if (buyBadge != null) buyBadge.SetText("x{0}", offer.Amount);
        if (adBadge != null) adBadge.SetText("x{0}", offer.AdAmount);

        ApplyLayout();
        RefreshAffordability();
        Show();
        if (newImpression && !string.IsNullOrEmpty(offer.BoosterId))
            LionEconomyAnalytics.OfferShown(offer.BoosterId, LionEconomyAnalytics.BoosterPopup);
    }

    protected override void OnShow()
    {
        if (CurrencyWallet.Instance != null)
        {
            CurrencyWallet.Instance.BalanceChanged -= HandleBalanceChanged;
            CurrencyWallet.Instance.BalanceChanged += HandleBalanceChanged;
        }
        RewardedAds.StatusChanged -= HandleAdStatusChanged;
        RewardedAds.StatusChanged += HandleAdStatusChanged;

        if (panel == null)
            return;

        panel.DOKill();
        panel.localScale = Vector3.one * 0.8f;
        panel.DOScale(1f, 0.25f).SetEase(Ease.OutBack).SetUpdate(true);
    }

    protected override void OnHide()
    {
        if (CurrencyWallet.Instance != null)
            CurrencyWallet.Instance.BalanceChanged -= HandleBalanceChanged;
        RewardedAds.StatusChanged -= HandleAdStatusChanged;
        StopAdPulse();
    }

    private void HandleBalanceChanged(int _)
    {
        RefreshAffordability();
    }

    private void HandleAdStatusChanged(bool _)
    {
        if (IsShowing)
            RefreshAffordability();
    }

    private bool AdOffered => adButton != null && grantFromAd != null && offer.AdAmount > 0;

    private void RefreshAffordability()
    {
        if (buyButton != null)
            buyButton.interactable = !busy && CurrencyWallet.Instance != null &&
                                     CurrencyWallet.Instance.Balance >= offer.Price;

        if (!AdOffered)
            return;

        bool ready = RewardedAds.IsReady;
        // A not-ready ad stays clickable (dimmed) so a tap can shake it instead of doing nothing.
        adButton.interactable = !busy;
        adGroup.alpha = ready ? 1f : 0.5f;
        if (ready && !busy && IsShowing)
            StartAdPulse();
        else
            StopAdPulse();
    }

    private void HandleCloseClicked()
    {
        if (!busy)
            Hide();
    }

    private void HandleBuyClicked()
    {
        if (busy)
            return;

        if (purchase != null && purchase())
        {
            Hide();
            return;
        }

        RefreshAffordability();
        if (panel != null)
            panel.DOPunchPosition(Vector3.right * 20f, 0.3f, 12).SetUpdate(true);
    }

    private void HandleAdClicked()
    {
        if (busy || !AdOffered)
            return;

        if (!RewardedAds.IsReady)
        {
            GameHaptics.Warning();
            StopAdPulse();
            adRect.DOKill();
            adRect.DOPunchPosition(Vector3.right * 18f, 0.3f, 12).SetUpdate(true);
            return;
        }

        string id = offer.BoosterId;
        int amount = offer.AdAmount;
        Action<int> grant = grantFromAd;

        busy = true;
        RefreshAffordability();
        bool started = RewardedAds.TryShow(
            RewardedAds.PlacementBooster,
            LionEconomyAnalytics.BoosterAdReward(id, amount),
            onRewarded: () =>
            {
                grant?.Invoke(amount);
                LionEconomyAnalytics.BoosterFromAd(id, amount, LionEconomyAnalytics.BoosterPopup);
                GameHaptics.Medium();
                busy = false;
                Hide();
            },
            onFinished: () =>
            {
                busy = false;
                if (IsShowing)
                    RefreshAffordability();
            });

        if (!started)
        {
            busy = false;
            RefreshAffordability();
        }
    }

    private void StartAdPulse()
    {
        if (adPulse != null && adPulse.IsActive())
            return;
        adRect.localScale = Vector3.one;
        adPulse = adRect.DOScale(1.06f, 0.55f)
            .SetEase(Ease.InOutSine)
            .SetLoops(-1, LoopType.Yoyo)
            .SetUpdate(true)
            .SetLink(adRect.gameObject);
    }

    private void StopAdPulse()
    {
        adPulse?.Kill();
        adPulse = null;
        if (adRect != null)
            adRect.localScale = Vector3.one;
    }

    // ---------------- Layout ----------------

    private void BuildAdButton()
    {
        if (buyButton == null)
            return;

        buyRect = (RectTransform)buyButton.transform;
        buyPosition = buyRect.anchoredPosition;
        buySize = buyRect.sizeDelta;
        if (priceText != null)
        {
            buyPricePosition = priceText.rectTransform.anchoredPosition;
            buyPriceSize = priceText.rectTransform.sizeDelta;
        }

        foreach (Transform child in buyRect)
        {
            if (child.GetComponent<Image>() != null)
            {
                buyCoin = (RectTransform)child;
                buyCoinPosition = buyCoin.anchoredPosition;
                break;
            }
        }

        buyBadge = CreateBadge(buyRect);

        GameObject clone = Instantiate(buyButton.gameObject, buyRect.parent, false);
        clone.name = "Watch Ad Button";
        clone.transform.SetSiblingIndex(buyRect.GetSiblingIndex() + 1);
        adRect = (RectTransform)clone.transform;
        adButton = clone.GetComponent<Button>();
        adButton.onClick.RemoveAllListeners();
        adButton.onClick.AddListener(HandleAdClicked);
        if (adButtonSprite != null && adButton.targetGraphic is Image adImage)
            adImage.sprite = adButtonSprite;

        adGroup = clone.GetComponent<CanvasGroup>();
        if (adGroup == null)
            adGroup = clone.AddComponent<CanvasGroup>();

        // The clone carries the buy button's coin, price and badge: turn them into video icon, label and x1.
        foreach (Transform child in adRect)
        {
            if (child.name == buyBadge.transform.parent.name)
                adBadge = child.GetComponentInChildren<TMP_Text>(true);
            else if (child.TryGetComponent(out TMP_Text label))
            {
                label.text = adLabel;
                label.enableAutoSizing = true;
                label.fontSizeMax = label.fontSize;
                label.fontSizeMin = 36f;
                label.rectTransform.sizeDelta = new Vector2(210f, 130f);
                label.rectTransform.anchoredPosition = new Vector2(52f, 12f);
            }
            else if (child.TryGetComponent(out Image icon))
            {
                icon.sprite = videoIconSprite != null ? videoIconSprite : icon.sprite;
                icon.preserveAspect = true;
                var rect = (RectTransform)child;
                rect.sizeDelta = new Vector2(108f, 108f);
                rect.anchoredPosition = new Vector2(-98f, 12f);
            }
        }

        clone.SetActive(false);
    }

    private TMP_Text CreateBadge(RectTransform button)
    {
        var badge = new GameObject("Count Badge", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)badge.transform;
        rect.SetParent(button, false);
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
        rect.sizeDelta = new Vector2(badgeSize, badgeSize);
        rect.anchoredPosition = new Vector2(-22f, -18f);
        badge.layer = button.gameObject.layer;

        var image = badge.GetComponent<Image>();
        image.sprite = badgeSprite;
        image.raycastTarget = false;
        image.enabled = badgeSprite != null;

        var textGo = new GameObject("Count", typeof(RectTransform));
        var textRect = (RectTransform)textGo.transform;
        textRect.SetParent(rect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(6f, 6f);
        textRect.offsetMax = new Vector2(-6f, 0f);
        textGo.layer = badge.layer;

        var text = textGo.AddComponent<TextMeshProUGUI>();
        if (priceText != null)
        {
            text.font = priceText.font;
            text.fontSharedMaterial = priceText.fontSharedMaterial;
        }
        text.alignment = TextAlignmentOptions.Center;
        text.enableAutoSizing = true;
        text.fontSizeMin = 18f;
        text.fontSizeMax = 46f;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    /// <summary>Side by side when the watch-ad option is offered, the original single buy button otherwise.</summary>
    private void ApplyLayout()
    {
        if (buyRect == null)
            return;

        bool ad = AdOffered;
        if (adRect != null)
            adRect.gameObject.SetActive(ad);

        if (!ad)
        {
            buyRect.anchoredPosition = buyPosition;
            buyRect.sizeDelta = buySize;
            if (buyCoin != null) buyCoin.anchoredPosition = buyCoinPosition;
            if (priceText != null)
            {
                priceText.rectTransform.anchoredPosition = buyPricePosition;
                priceText.rectTransform.sizeDelta = buyPriceSize;
            }
            return;
        }

        float half = (buttonWidth + buttonGap) * 0.5f;
        var size = new Vector2(buttonWidth, buySize.y);
        buyRect.anchoredPosition = buyPosition + new Vector2(-half, 0f);
        buyRect.sizeDelta = size;
        adRect.anchoredPosition = buyPosition + new Vector2(half, 0f);
        adRect.sizeDelta = size;

        if (buyCoin != null) buyCoin.anchoredPosition = new Vector2(-98f, buyCoinPosition.y);
        if (priceText != null)
        {
            priceText.enableAutoSizing = true;
            priceText.fontSizeMax = Mathf.Max(priceText.fontSizeMax, priceText.fontSize);
            priceText.fontSizeMin = 36f;
            priceText.rectTransform.sizeDelta = new Vector2(210f, buyPriceSize.y);
            priceText.rectTransform.anchoredPosition = new Vector2(52f, buyPricePosition.y);
        }
    }
}
