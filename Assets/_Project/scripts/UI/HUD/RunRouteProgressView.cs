using TMPro;
using UnityEngine;
using Subject42.Combat.Telekinetic;

/// <summary>Projects route state into authored gameplay and selection prefabs.</summary>
public sealed class RunRouteProgressView : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI sectorText;
    [SerializeField] private TextMeshProUGUI objectiveText;
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private GameObject specialIcon;
    [SerializeField] private TextMeshProUGUI rewardText;
    internal RectTransform RewardStrip => (RectTransform)rewardText.transform.parent;
    private int displayedSector, displayedTotal;
    private string displayedObjectiveKey;
    private AnomalyPowerType? displayedPower;
    private int displayedRank, displayedEvents = -1;
    private bool atMaximum;
    private TextAlignmentOptions objectiveAlignment;
    private void Awake()
    {
        if (objectiveText == null) return;
        objectiveAlignment = objectiveText.alignment;
    }
    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
    }
    private void RefreshLanguage(GameLanguage _) => Refresh();
    public void ShowCurrent(int sector, int total) => Show(sector, total);
    public void Hide() => canvasGroup.alpha = 0f;
    private void Show(int sector, int total)
    {
        displayedSector = Mathf.Clamp(sector, RunRoute.TutorialSector, Mathf.Max(1, total));
        displayedTotal = Mathf.Max(1, total);
        canvasGroup.alpha = 1f;
        Refresh();
    }
    public void ShowObjective(int sector, int total, string objectiveKey, ProductionAnomalySite site, AnomalyInventory slot)
    {
        var power = slot.CurrentItem != null ? slot.CurrentItem.PowerType : site?.SpecialPower;
        int events = site != null ? site.CompletedMainEvents : -1;
        canvasGroup.alpha = objectiveKey == null ? 0f : 1f;
        if (displayedSector == sector && displayedTotal == total &&
            displayedObjectiveKey == objectiveKey && displayedEvents == events &&
            displayedPower == power && displayedRank == slot.Level) return;
        displayedSector = sector;
        displayedTotal = total;
        displayedObjectiveKey = objectiveKey;
        displayedEvents = events;
        displayedPower = power;
        displayedRank = slot.Level;
        atMaximum = slot.AtMaximum;
        Refresh();
    }
    private void Refresh()
    {
        bool tutorial = displayedSector == RunRoute.TutorialSector;
        if (sectorText != null)
        {
            if (tutorial) sectorText.text = string.Empty;
            else sectorText.SetText("{0}/{1}", displayedSector, displayedTotal);
        }
        if (objectiveText != null)
        {
            objectiveText.text = tutorial ? LocalizationService.Instance.Get("run.tutorialSectorLabel") : displayedObjectiveKey == null
                ? string.Empty : LocalizationService.Instance.Get(displayedObjectiveKey);
            objectiveText.alignment = tutorial ? TextAlignmentOptions.Center : objectiveAlignment;
        }
        if (specialIcon != null) specialIcon.SetActive(displayedEvents >= 0);
        bool showPower = displayedPower.HasValue && !tutorial;
        RewardStrip.gameObject.SetActive(showPower);
        if (!showPower) return;
        var language = LocalizationService.Instance;
        string title = language.Get("site.power." + displayedPower.Value);
        if (displayedRank > 0) title += " " + TelekineticBuild.Roman(displayedRank);
        if (displayedEvents >= 0)
        {
            string next = atMaximum ? language.Get("site.maxChoice") : TelekineticBuild.Roman(displayedRank + 1);
            title = $"{displayedEvents}/2   ·   {title}" + (displayedRank == 0 ? " " : " → ") + next;
        }
        rewardText.text = title;
    }
}
