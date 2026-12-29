using Subject42.Combat.OrbitalStation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Updates the vitals layout authored in GameplayHUD.</summary>
[RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
internal sealed class CombatVitalsHud : MonoBehaviour
{
    [SerializeField] private CanvasGroup visibility;
    [SerializeField] private Image portrait;
    [SerializeField] private RectTransform relayRow, energyStat, coreStat;
    [SerializeField] private TMP_Text energy, cores, relayCaption, relayTime;
    [SerializeField] private float relayHeight = 106f;
    [SerializeField] private TMP_Text conditionText;
    internal RectTransform ConditionStrip => conditionText != null ? (RectTransform)conditionText.transform.parent : null;
    private WorldRuleData shownRule;
    private GameLanguage shownRuleLanguage;
    private Vector2 shownWind, shownNextWind;
    private static readonly string[] WindDirections = { "right", "upRight", "up", "upLeft", "left", "downLeft", "down", "downRight" };

    private RectTransform panel;
    private float compactHeight;
    private int shownEnergy = -1, shownCapacity = -1, shownCores = -1, shownTempo = -1;
    private int shownRelaySeconds = -1, shownRelayTotal = -1;
    private string relayFormat;

    internal void SetVisible(bool visible) => visibility.alpha = visible ? 1f : 0f;

    internal void ShowSubject(CharacterData subject)
    {
        portrait.sprite = subject != null ? subject.GameplayIcon : null;
        portrait.enabled = portrait.sprite != null;
    }

    internal void Refresh(OrbitalStationRuntime station, OrbitalRelayEvent relay, bool relayPanelVisible)
    {
        if (panel == null)
        {
            panel = (RectTransform)transform;
            compactHeight = panel.sizeDelta.y;
        }

        // The timed objective and the condition share the row below health.
        // Re-read the current rule on exit, including language or wind changes.
        RefreshCondition(relayPanelVisible ? null : WorldRuleController.Instance);

        var rig = station != null && station.IsInitialized ? station.Rig : null;
        bool legacyEnergy = rig != null && !rig.UsesDirectedAim;
        bool tempo = rig != null && rig.HasMovementTempo;
        bool showEnergy = legacyEnergy || tempo;
        if (energyStat.gameObject.activeSelf != showEnergy) energyStat.gameObject.SetActive(showEnergy);
        if (tempo)
        {
            // Reuse the compact bolt slot as a percentage, not an obsolete energy meter.
            if (shownTempo < 0) energyStat.name = "Movement tempo";
            int percent = Mathf.RoundToInt(rig.MovementTempoBonus * 100f);
            if (shownTempo != percent)
            {
                shownTempo = percent;
                energy.SetText("FR +{0}%", percent);
            }
            shownEnergy = shownCapacity = -1;
        }
        else if (legacyEnergy)
        {
            if (shownEnergy < 0) energyStat.name = "Rotation energy";
            shownTempo = -1;
            int capacity = Mathf.CeilToInt(rig.RotationCapacity);
            int current = Mathf.Clamp(Mathf.CeilToInt(rig.RotationEnergy), 0, capacity);
            if (shownEnergy != current || shownCapacity != capacity)
            {
                shownEnergy = current;
                shownCapacity = capacity;
                energy.SetText("{0}/{1}", current, capacity);
            }
        }
        else shownTempo = -1;

        var wallet = CurrencyManager.Instance;
        if (coreStat.gameObject.activeSelf != (wallet != null)) coreStat.gameObject.SetActive(wallet != null);
        if (wallet != null && shownCores != wallet.TotalCores)
        {
            shownCores = wallet.TotalCores;
            cores.text = shownCores.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var snapshot = relay != null ? relay.Snapshot : default;
        bool stabilizing = snapshot.Phase == OrbitalRelayPhase.Stabilization;
        if (relayRow.gameObject.activeSelf != stabilizing)
        {
            relayRow.gameObject.SetActive(stabilizing);
            float newHeight = stabilizing ? relayHeight : compactHeight;
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, newHeight);
        }
        if (!stabilizing) return;

        var localization = LocalizationService.EnsureExists();
        relayCaption.text = localization.Get(snapshot.Intercept
            ? snapshot.AimRequired ? "event.intercept.aim" : "event.intercept.step"
            : "hud.relay.stabilization");
        string format = localization.Get("hud.relay.time");
        int remaining = Mathf.CeilToInt(snapshot.RemainingTime);
        int total = Mathf.CeilToInt(relay.StabilizationDuration);
        if (remaining != shownRelaySeconds || total != shownRelayTotal || format != relayFormat)
        {
            shownRelaySeconds = remaining;
            shownRelayTotal = total;
            relayFormat = format;
            relayTime.SetText(format, remaining, total);
        }
    }

    private void RefreshCondition(WorldRuleController controller)
    {
        if (conditionText == null) return;
        var rule = controller != null ? controller.ActiveRule : null;
        bool show = rule != null && rule.RuleType != WorldRuleType.None;
        var row = conditionText.transform.parent.gameObject;
        if (row.activeSelf != show) row.SetActive(show);
        if (!show) { shownRule = null; return; }
        var language = LocalizationService.EnsureExists();
        Vector2 wind = rule.RuleType == WorldRuleType.Wind ? controller.ActiveWindDirection : Vector2.zero;
        Vector2 next = rule.RuleType == WorldRuleType.Wind ? controller.PendingWindDirection : Vector2.zero;
        if (shownRule == rule && shownRuleLanguage == language.CurrentLanguage && shownWind == wind && shownNextWind == next) return;
        shownRule = rule;
        shownRuleLanguage = language.CurrentLanguage;
        shownWind = wind;
        shownNextWind = next;
        string label = language.Get("hud.condition") + " · " + rule.DisplayName;
        if (wind.sqrMagnitude > .0001f) label += " " + WindDirectionName(language, wind);
        if (next.sqrMagnitude > .0001f) label += " · " + language.Get("hud.wind.next") + " " + WindDirectionName(language, next);
        conditionText.text = label;
    }

    private static string WindDirectionName(LocalizationService language, Vector2 direction)
    {
        int octant = Mathf.RoundToInt(Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg / 45f);
        return language.Get("hud.wind." + WindDirections[(octant + 8) % 8]);
    }
}
