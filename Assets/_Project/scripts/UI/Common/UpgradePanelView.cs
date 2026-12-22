using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UpgradePanelView : MonoBehaviour
{
    [Header("Texts")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI subtitleText;

    [Header("Cards")]
    [SerializeField] private UpgradeCardView[] cardViews;
    public IReadOnlyList<UpgradeCardView> CardViews => cardViews;
    public void SetConstructorCovered(bool covered) => panelAnimation.SetConstructorCovered(covered);

    [Header("Animation")]
    [SerializeField] private UpgradePanelAnimation panelAnimation;

    [Header("World Event Reward")]
    [SerializeField, Min(0f)] private float rewardCardInitialDelay = 0.16f;
    [SerializeField, Min(0f)] private float rewardCardRevealDuration = 0.16f;
    [SerializeField, Min(0f)] private float rewardCardDelay = 0.06f;
    [SerializeField, Range(0.1f, 1f)]
    private float rewardCardStartScale = 0.92f;

    private string displayedTitleKey;
    private string displayedSubtitleKey;
    private int? displayedLevel;

    private readonly List<CanvasGroup> rewardCardGroups = new();
    private Coroutine rewardRevealRoutine;

    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;

    private void RefreshLanguage(GameLanguage language)
    {
        var localization = LocalizationService.EnsureExists();
        string title = localization.Get(displayedTitleKey ?? string.Empty);
        if (titleText != null)
            titleText.text = displayedLevel.HasValue ? string.Format(title, displayedLevel.Value) : title;
        if (subtitleText != null)
            subtitleText.text = localization.Get(displayedSubtitleKey ?? string.Empty);
    }

    private void Awake()
    {
        if (panelAnimation == null)
            panelAnimation = GetComponent<UpgradePanelAnimation>();
    }

    public void Show(int level, IReadOnlyList<UpgradeData> upgrades, Action<UpgradeData> onUpgradeSelected) =>
        Open("reward.panel.level", "reward.panel.chooseUpgrade", upgrades, onUpgradeSelected, level: level);

    public void Show(string title, string subtitle, IReadOnlyList<UpgradeData> upgrades,
        Action<UpgradeData> onUpgradeSelected) =>
        Open(title, subtitle, upgrades, onUpgradeSelected);

    public void ShowWorldEventReward(string title, string subtitle, IReadOnlyList<UpgradeData> upgrades,
        Action<UpgradeData> onUpgradeSelected) =>
        Open(title, subtitle, upgrades, onUpgradeSelected, reveal: true);

    private void Open(string title, string subtitle, IReadOnlyList<UpgradeData> upgrades,
        Action<UpgradeData> onUpgradeSelected, int? level = null, bool reveal = false)
    {
        StopRewardReveal();
        displayedLevel = level;
        displayedTitleKey = title;
        displayedSubtitleKey = subtitle;
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        RefreshLanguage(LocalizationService.EnsureExists().CurrentLanguage);
        SetupUpgradeCards(upgrades, onUpgradeSelected);
        if (reveal) PrepareRewardCards();
        RebuildCardsLayout();
        panelAnimation?.PlayShow();
        if (reveal) rewardRevealRoutine = StartCoroutine(RevealRewardCards());
    }

    public void Hide() => gameObject.SetActive(false);

    private void SetupUpgradeCards(
        IReadOnlyList<UpgradeData> upgrades,
        Action<UpgradeData> onUpgradeSelected)
    {
        int sourceIndex = 0;
        for (int i = 0; i < cardViews.Length; i++)
        {
            if (cardViews[i] == null)
                continue;

            while (upgrades != null && sourceIndex < upgrades.Count && upgrades[sourceIndex] == null)
                sourceIndex++;
            cardViews[i].Setup(upgrades != null && sourceIndex < upgrades.Count ? upgrades[sourceIndex++] : null, onUpgradeSelected);
        }
    }

    private void PrepareRewardCards()
    {
        rewardCardGroups.Clear();

        for (int i = 0; i < cardViews.Length; i++)
        {
            UpgradeCardView cardView = cardViews[i];

            if (cardView == null || !cardView.gameObject.activeSelf)
                continue;

            CanvasGroup group = cardView.GetComponent<CanvasGroup>();

            if (group == null)
                group = cardView.gameObject.AddComponent<CanvasGroup>();

            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
            cardView.transform.localScale =
                Vector3.one * rewardCardStartScale;
            rewardCardGroups.Add(group);
        }
    }

    private IEnumerator RevealRewardCards()
    {
        yield return WaitUnscaled(rewardCardInitialDelay);

        for (int i = 0; i < rewardCardGroups.Count; i++)
        {
            CanvasGroup group = rewardCardGroups[i];

            if (group == null)
                continue;

            yield return RevealRewardCard(group);

            if (i + 1 < rewardCardGroups.Count)
                yield return WaitUnscaled(rewardCardDelay);
        }

        rewardRevealRoutine = null;
    }

    private IEnumerator RevealRewardCard(CanvasGroup group)
    {
        RectTransform card = group.transform as RectTransform;
        float duration = Mathf.Max(0f, rewardCardRevealDuration);

        if (duration <= 0f)
        {
            CompleteRewardCard(group, card);
            yield break;
        }

        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - Mathf.Pow(1f - t, 3f);
            group.alpha = eased;

            if (card != null)
            {
                card.localScale = Vector3.LerpUnclamped(
                    Vector3.one * rewardCardStartScale,
                    Vector3.one,
                    eased
                );
            }

            yield return null;
        }

        CompleteRewardCard(group, card);
    }

    private IEnumerator WaitUnscaled(float duration)
    {
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private void CompleteRewardCard(
        CanvasGroup group,
        RectTransform card)
    {
        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;

        if (card != null)
            card.localScale = Vector3.one;
    }

    private void StopRewardReveal()
    {
        if (rewardRevealRoutine != null)
        {
            StopCoroutine(rewardRevealRoutine);
            rewardRevealRoutine = null;
        }

        for (int i = 0; i < rewardCardGroups.Count; i++)
        {
            CanvasGroup group = rewardCardGroups[i];

            if (group == null)
                continue;

            CompleteRewardCard(group, group.transform as RectTransform);
        }

        rewardCardGroups.Clear();
    }

    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
        StopRewardReveal();
    }

    private void RebuildCardsLayout()
    {
        foreach (var card in cardViews)
        {
            if (card == null || card.transform.parent is not RectTransform root) continue;
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            break;
        }
    }
}
