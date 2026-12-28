using System;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UpgradeCardView : MonoBehaviour
{
    [Header("Root")]
    [SerializeField] private Button button;

    [Header("Content")]
    [SerializeField] private Image iconImage;
    [SerializeField, Min(0)] private float orbitalIconInset = 16f;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private TextMeshProUGUI rewardTypeLabel;
    [SerializeField] private TextMeshProUGUI rewardDetailLabel;
    [SerializeField] private TextMeshProUGUI rankChangeText;
    [SerializeField] private Vector4 compactDescriptionMargins;

    [Header("Category Colors")]
    [SerializeField] private Color numericColor = new Color(0.239216f, 0.552941f, 1f, 1f);
    [SerializeField] private Color behaviorColor = new Color(0.94902f, 0.662745f, 0.231373f, 1f);

    [SerializeField] private Image categoryFrameImage;

    private UpgradeData currentUpgrade;
    private Action<UpgradeData> onClicked;
    private UICardHoverAnimation hoverAnimation;
    private Vector2 defaultIconOffsetMin;
    private Vector2 defaultIconOffsetMax;
    private Vector4 defaultDescriptionMargins;

    private void Awake()
    {
        if (button == null)
            button = GetComponent<Button>();

        hoverAnimation = GetComponent<UICardHoverAnimation>();
        if (descriptionText != null) defaultDescriptionMargins = descriptionText.margin;
        if (iconImage != null && orbitalIconInset > 0f)
        {
            defaultIconOffsetMin = iconImage.rectTransform.offsetMin;
            defaultIconOffsetMax = iconImage.rectTransform.offsetMax;
        }

        if (button != null)
            button.onClick.AddListener(HandleClick);
    }

    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;

    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
    }

    private void RefreshLanguage(GameLanguage language)
    {
        if (currentUpgrade is OrbitalRewardData orbital)
            orbital.PresentationOwner?.RefreshPresentation(RunStateManager.Instance?.OrbitalStationState);
        if (currentUpgrade != null) RefreshContent(currentUpgrade);
    }

    private void OnDestroy()
    {
        if (button != null)
            button.onClick.RemoveListener(HandleClick);
    }

    public void Setup(UpgradeData upgrade, Action<UpgradeData> clickCallback)
    {
        currentUpgrade = upgrade;
        onClicked = clickCallback;
        gameObject.SetActive(upgrade != null);
        if (button != null) button.interactable = upgrade != null;
        if (upgrade != null) RefreshContent(upgrade);
    }

    private void RefreshContent(UpgradeData upgrade)
    {
        var orbitalReward = upgrade as OrbitalRewardData;
        var rank = upgrade as TelekineticRankRewardData;
        if (iconImage != null && orbitalIconInset > 0f)
        {
            float inset = orbitalReward != null || rank != null ? orbitalIconInset : 0f;
            if (orbitalReward?.CardType is RigRewardCardType.Module or RigRewardCardType.Upgrade) inset += 10f;
            iconImage.rectTransform.offsetMin = defaultIconOffsetMin + Vector2.one * inset;
            iconImage.rectTransform.offsetMax = defaultIconOffsetMax - Vector2.one * inset;
        }
        bool compact = orbitalReward != null && orbitalReward.CardType != RigRewardCardType.None;
        if (descriptionText != null)
            descriptionText.margin = compact ? compactDescriptionMargins : defaultDescriptionMargins;
        SetText(titleText, LocalizationService.EnsureExists().Get(upgrade.upgradeName));
        if (rankChangeText != null)
        {
            rankChangeText.gameObject.SetActive(rank != null);
            SetText(rankChangeText, rank?.RankChange);
        }

        string description = rank != null && rankChangeText != null
            ? rank.Location
            : ProductionUpgradePresentation.GetCardDescription(upgrade);
        if (!compact && orbitalReward != null)
            description = OrbitalCategories.Label(orbitalReward.EffectCategory) + "\n\n" + description;
        SetText(descriptionText, description);

        SetCompactLabels(orbitalReward);
        if (button is RewardCardButton rewardButton) rewardButton.SetReward(upgrade);
        if (categoryFrameImage != null)
            categoryFrameImage.color = compact && button != null ? button.colors.normalColor : GetCategoryColor(upgrade.category);

        if (iconImage != null)
        {
            var icon = orbitalReward != null ? OrbitalRewardIconResolver.Resolve(orbitalReward)
                : rank != null ? OrbitalRewardIconResolver.Resolve(rank.Part)
                : new OrbitalRewardIconResolver.Icon(upgrade.icon, GetCategoryColor(upgrade.category));
            OrbitalRewardIconView.Set(iconImage, icon);
        }
        hoverAnimation?.RefreshRestingState();
    }

    private void HandleClick()
    {
        if (currentUpgrade == null)
            return;

        onClicked?.Invoke(currentUpgrade);
    }

    private void SetCompactLabels(OrbitalRewardData reward)
    {
        var type = reward?.CardType ?? RigRewardCardType.None;
        if (rewardTypeLabel != null)
        {
            rewardTypeLabel.gameObject.SetActive(type != RigRewardCardType.None);
            if (type != RigRewardCardType.None)
            {
                var (key, accent) = type switch
                {
                    RigRewardCardType.Weapon => ("reward.rig.type.weapon", Subject42UITheme.Cyan),
                    RigRewardCardType.Module => ("reward.rig.type.module", new Color32(0xB3, 0x96, 0xF5, 255)),
                    RigRewardCardType.Upgrade => ("reward.rig.type.upgrade", new Color32(0x74, 0xC9, 0xA6, 255)),
                    _ => ("reward.rig.type.construction", new Color32(0x68, 0xCB, 0xD9, 255))
                };
                string label = LocalizationService.EnsureExists().Get(key);
                SetText(rewardTypeLabel, reward.CanPairWithOwnedPart ? label + " · I + I" : label);
                rewardTypeLabel.color = accent;
            }
        }

        if (rewardDetailLabel != null)
        {
            string detail = type == RigRewardCardType.None ? null : reward.CardDetail;
            if (type is RigRewardCardType.Weapon or RigRewardCardType.Module &&
                OrbitalRewardProvider.GetRigPart(reward.RewardKind) is { } part)
            {
                var cells = TelekineticItem.Shape(part);
                var extent = Vector2Int.zero;
                foreach (var cell in cells) extent = Vector2Int.Max(extent, cell);
                string footprint = $"{extent.x + 1} × {extent.y + 1}";
                if (cells.Count < (extent.x + 1) * (extent.y + 1)) footprint = "L  " + footprint;
                detail = string.IsNullOrEmpty(detail) ? footprint : $"{footprint} · {detail}";
            }
            rewardDetailLabel.gameObject.SetActive(!string.IsNullOrEmpty(detail));
            SetText(rewardDetailLabel, detail);
        }
    }

    private Color GetCategoryColor(UpgradeCategory category)
    {
        return category switch
        {
            UpgradeCategory.Numeric => numericColor,
            UpgradeCategory.Behavior => behaviorColor,
            _ => numericColor
        };
    }

    private void SetText(TextMeshProUGUI text, string value)
    {
        if (text != null)
        {
            text.enabled = true;
            text.alpha = 1f;
            text.text = value ?? string.Empty;
        }
    }
}
