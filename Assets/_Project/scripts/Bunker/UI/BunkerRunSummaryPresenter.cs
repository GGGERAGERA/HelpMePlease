using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class BunkerRunSummaryPresenter : MonoBehaviour
{
    [SerializeField, Min(0f)] private float showDelay = 0.25f;
    [SerializeField] private RectTransform notification;
    [SerializeField] private CanvasGroup notificationGroup;
    [SerializeField] private TextMeshProUGUI displayedTitle;
    [SerializeField] private TextMeshProUGUI displayedGold;
    [SerializeField] private TextMeshProUGUI displayedExtraGold;
    [SerializeField] private ExpeditionCoreSummaryView coreRewards;
    private RunSummary displayedSummary;
    private bool displayedEscapeUpdate;
    private bool displayedProtocolCompletion;
    private TextMeshProUGUI displayedDiscovery;

    private void OnEnable() => LocalizationService.Instance.LanguageChanged += HandleLanguageChanged;
    private void HandleLanguageChanged(GameLanguage language)
    {
        if (!notification.gameObject.activeSelf) return;
        if (displayedSummary?.IsTrial == true)
        {
            displayedTitle.text = LocalizationService.Instance.Get(TrialTitle(displayedSummary));
            displayedGold.text = TrialDetail(displayedSummary);
            return;
        }
        string reasonKey = displayedSummary?.EndReason switch
        {
            RunEndReason.PlayerDied => "bunker.summary_interrupted",
            RunEndReason.Victory => "bunker.summary_completed",
            _ => "bunker.summary_return"
        };
        displayedTitle.text = LocalizationService.Instance.Get(displayedProtocolCompletion ? "escape.objective.completed" : displayedEscapeUpdate ? "bunker.summary_protocol" : reasonKey);
        displayedGold.text = displayedProtocolCompletion && displayedSummary == null ? LocalizationService.Instance.Get("escape.completion_message") : displayedEscapeUpdate ? LocalizationService.Instance.Get("bunker.summary_access")
            : string.Format(LocalizationService.Instance.Get("bunker.summary_gold"), displayedSummary.GoldEarned);
        if (displayedExtraGold.gameObject.activeSelf)
            displayedExtraGold.text = string.Format(LocalizationService.Instance.Get("bunker.summary_gold"), displayedSummary.GoldEarned);
        if (displayedDiscovery != null) displayedDiscovery.text = DiscoveryText(displayedSummary);
    }

    private const float VisibleDuration = 7f;
    private const float FadeDuration = 0.2f;

    private IEnumerator Start()
    {
        while (SceneTransitionOverlay.IsTransitioning) yield return null;
        yield return new WaitForSecondsRealtime(showDelay);

        MetaProgressionManager meta = MetaProgressionManager.EnsureExists();
        bool legacyAccessUpdated = meta.HasEscapeUpdate;
        // A defeated ordinary Guardian may update old access keys, but cannot fund
        // the current core project. Never present that legacy flag as paid progress.
        bool escapeUpdated = legacyAccessUpdated && !meta.HasEscapeProtocol;
        bool protocolCompleted = meta.HasEscapeProtocolCompletionUpdate;
        RunSummary summary = null;
        if (RunStateManager.Instance != null)
            RunStateManager.Instance.TryConsumeLastRunSummary(out summary);
        if (summary?.IsTrial == true)
        {
            // A trial cannot consume pending story/access announcements.
            legacyAccessUpdated = escapeUpdated = protocolCompleted = false;
        }
        if (summary == null && !escapeUpdated && !protocolCompleted)
        {
            if (legacyAccessUpdated) meta.AcknowledgeEscapeUpdate();
            yield break;
        }

        notification.gameObject.SetActive(true);
        notificationGroup.alpha = 1f;
        notification.sizeDelta = new Vector2(520f, escapeUpdated && summary != null ? 140f : 100f);
        TextMeshProUGUI title = displayedTitle;
        displayedSummary = summary;
        displayedEscapeUpdate = escapeUpdated;
        displayedProtocolCompletion = protocolCompleted;
        string reason = summary?.EndReason switch
        {
            RunEndReason.PlayerDied => LocalizationService.Instance.Get("bunker.summary_interrupted"),
            RunEndReason.Victory => LocalizationService.Instance.Get("bunker.summary_completed"),
            _ => LocalizationService.Instance.Get("bunker.summary_return")
        };
        SetLine(title, summary?.IsTrial == true ? LocalizationService.Instance.Get(TrialTitle(summary)) : protocolCompleted ? LocalizationService.Instance.Get("escape.objective.completed") : escapeUpdated ? LocalizationService.Instance.Get("bunker.summary_protocol") : reason, escapeUpdated && summary != null ? 0.8f : 0.7f);
        TextMeshProUGUI gold = displayedGold;
        gold.name = "GoldEarned";
        gold.gameObject.SetActive(true);
        SetLine(gold, summary?.IsTrial == true ? TrialDetail(summary) : protocolCompleted && summary == null ? LocalizationService.Instance.Get("escape.completion_message") : escapeUpdated ? LocalizationService.Instance.Get("bunker.summary_access") : string.Format(LocalizationService.Instance.Get("bunker.summary_gold"), summary.GoldEarned),
            escapeUpdated && summary != null ? 0.5f : 0.3f);
        displayedExtraGold.gameObject.SetActive(escapeUpdated && summary != null);
        if (escapeUpdated)
        {
            if (summary != null)
            {
                TextMeshProUGUI earned = displayedExtraGold;
                earned.gameObject.SetActive(true);
                SetLine(earned, string.Format(LocalizationService.Instance.Get("bunker.summary_gold"), summary.GoldEarned), 0.2f);
            }
        }
        if (legacyAccessUpdated) meta.AcknowledgeEscapeUpdate();

        if (summary?.Cores != null)
        {
            notification.sizeDelta = new Vector2(560f, 264f);
            SetLine(title, title.text, .88f);
            SetLine(gold, gold.text, .74f);
            if (displayedExtraGold.gameObject.activeSelf) SetLine(displayedExtraGold, displayedExtraGold.text, .62f);
        }
        if (summary?.OpenedSurfaceSectors is { Length: > 0 })
        {
            displayedDiscovery = Instantiate(displayedGold, notification);
            displayedDiscovery.name = "RouteDiscovery";
            displayedDiscovery.color = new Color32(116, 220, 203, 255);
            if (summary.Cores != null)
            {
                notification.sizeDelta = new Vector2(560f, 320f);
                SetLine(title, title.text, .88f);
                SetLine(gold, gold.text, .76f);
                if (displayedExtraGold.gameObject.activeSelf) SetLine(displayedExtraGold, displayedExtraGold.text, .65f);
                SetLine(displayedDiscovery, DiscoveryText(summary), .55f);
            }
            else
            {
                notification.sizeDelta = new Vector2(560f, 200f);
                SetLine(title, title.text, .83f);
                SetLine(gold, gold.text, .62f);
                if (displayedExtraGold.gameObject.activeSelf) SetLine(displayedExtraGold, displayedExtraGold.text, .42f);
                SetLine(displayedDiscovery, DiscoveryText(summary), .20f);
            }
        }
        coreRewards.Show(summary?.Cores);
        if (protocolCompleted) meta.AcknowledgeEscapeProtocolCompletion();

        yield return FadeSummary();
        if (summary?.IsTrial != true) BunkerAmbientBarks.Instance?.TryPlayEvent("return_from_run");
    }

    public void PresentLocalTrial(RunSummary summary)
    {
        if (summary?.IsTrial != true || !isActiveAndEnabled) return;
        StopAllCoroutines();
        displayedSummary = summary;
        displayedEscapeUpdate = displayedProtocolCompletion = false;
        if (displayedDiscovery != null) { Destroy(displayedDiscovery.gameObject); displayedDiscovery = null; }
        notification.gameObject.SetActive(true);
        notificationGroup.alpha = 1f;
        notification.sizeDelta = new Vector2(520f, 100f);
        displayedGold.gameObject.SetActive(true);
        displayedExtraGold.gameObject.SetActive(false);
        SetLine(displayedTitle, LocalizationService.Instance.Get(TrialTitle(summary)), .7f);
        SetLine(displayedGold, TrialDetail(summary), .3f);
        coreRewards.Show(null);
        StartCoroutine(FadeSummary());
    }

    private IEnumerator FadeSummary()
    {
        yield return new WaitForSecondsRealtime(VisibleDuration);
        float elapsed = 0f;
        while (elapsed < FadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            notificationGroup.alpha = 1f - Mathf.Clamp01(elapsed / FadeDuration);
            yield return null;
        }
        Hide();
    }

    private static string TrialTitle(RunSummary summary) => summary.EndReason switch
    {
        RunEndReason.TrialCompleted => "trial.summary.completed",
        RunEndReason.PlayerDied => "trial.summary.died",
        _ => "trial.summary.cancelled"
    };
    private static string TrialDetail(RunSummary summary) => string.Format(
        LocalizationService.Instance.Get("trial.summary.detail"), (int)summary.RunTime,
        summary.TrialBestSeconds, summary.GoldEarned);

    private static string DiscoveryText(RunSummary summary) => SurfaceMapBriefing.Format("bunker.summary_discovery", string.Join(", ", summary.OpenedSurfaceSectors));

    private static void SetLine(TextMeshProUGUI text, string content, float anchorY)
    {
        text.text = content;
        text.fontSize = 20f;
        text.enableAutoSizing = true;
        text.fontSizeMin = 16f;
        text.fontSizeMax = 20f;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(0f, anchorY);
        rect.anchorMax = new Vector2(1f, anchorY);
        rect.pivot = Vector2.one * 0.5f;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(-32f, 32f);
        rect.localScale = Vector3.one;
    }

    private void LateUpdate()
    {
        // Returning loot is informational. Once the player opens a station or route,
        // the summary must not obstruct the next interaction.
        if (notification.gameObject.activeSelf && BunkerContext.Instance?.Panels?.IsAnyPanelOpen == true) Hide();
    }

    private void Hide() => notification.gameObject.SetActive(false);

    private void OnDisable()
    {
        if (LocalizationService.Instance != null)
            LocalizationService.Instance.LanguageChanged -= HandleLanguageChanged;
        Hide();
    }
}
