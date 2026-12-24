using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Route briefing laid out in pixels on the route's 1600×900 reference canvas.</summary>
public sealed class SurfaceRouteCard : MonoBehaviour
{
    [SerializeField] private Image panel;
    [SerializeField] private Button launch;
    [SerializeField] private TMP_Text title, action, modifier, duration, reward, difficulty;
    [SerializeField] private TMP_Text modifierLabel, durationLabel, rewardLabel, difficultyLabel;

    internal Button Launch => launch;

    internal void Show(RouteNode node, bool canLaunch)
    {
        panel.gameObject.SetActive(node != null);
        if (node == null) return;

        panel.raycastTarget = canLaunch;
        launch.gameObject.SetActive(canLaunch);
        action.text = L("route.confirm");
        // The entry is a permanent expedition; later nodes are local sector slots.
        title.text = node.Expedition != null ? F("route.expedition_name", node.Expedition.Id) : F("route.node.name", node.Row + 1);

        var assignment = node.Expedition != null ? MetaProgressionManager.Instance?.Missions?.ActiveAssignmentAt(node.Expedition.Id) : null;
        if (assignment != null) title.text = node.Expedition.Id + " · " + L(assignment.RouteLabel);
        modifierLabel.text = L("route.weather");
        durationLabel.text = L("route.duration");
        rewardLabel.text = L("route.reward");
        difficultyLabel.text = L("route.difficulty");

        var rule = node.WorldRule;
        var ruleType = rule?.RuleType ?? WorldRuleType.None;
        modifier.text = ruleType == WorldRuleType.None ? L("route.weather.clear") : SentenceCase(rule.DisplayName);
        duration.text = Duration(node);
        string rewardKey = node.RewardProfile switch
        {
            RewardProfile.WeaponLevel => "route.reward.weapon",
            RewardProfile.ModuleLevel => "route.reward.module",
            _ => null
        };
        rewardLabel.gameObject.SetActive(rewardKey != null);
        reward.gameObject.SetActive(rewardKey != null);
        if (rewardKey != null) reward.text = L(rewardKey);
        difficulty.text = Difficulty(node);
        difficulty.color = SignalFor(node.Difficulty);
    }

    internal static Color32 SignalFor(RouteDifficulty difficulty) => difficulty switch
    {
        RouteDifficulty.Easy => new Color32(95, 235, 206, 255),
        RouteDifficulty.Hard => new Color32(255, 130, 113, 255),
        _ => SurfaceRoutePresentation.Signal
    };

    internal static string Duration(RouteNode node) => F("route.duration.value", node.DurationSeconds);
    internal static string Difficulty(RouteNode node) => L(node.Difficulty switch
        {
            RouteDifficulty.Easy => "route.difficulty.easy",
            RouteDifficulty.Hard => "route.difficulty.hard",
            _ => "route.difficulty.medium"
        });

    private static string SentenceCase(string value) => value.Length < 2
        ? value
        : value.Substring(0, 1) + value.Substring(1).ToLowerInvariant();

    private static string L(string key) => SurfaceMapBriefing.Text(key);
    private static string F(string key, params object[] args) => SurfaceMapBriefing.Format(key, args);
}
