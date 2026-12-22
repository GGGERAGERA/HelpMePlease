using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Route briefing laid out in pixels on the route's 1600×900 reference canvas.</summary>
public sealed class SurfaceRouteCard : MonoBehaviour
{
    private const float Width = 512f;
    private const float Height = 584f;
    private static readonly Color Ink = new Color32(34, 31, 25, 255);
    private static readonly Color LabelInk = new Color32(83, 77, 61, 255);
    [SerializeField] private Image panel;
    [SerializeField] private Button launch;
    [SerializeField] private TMP_Text title, action, modifier, duration, reward, difficulty;
    [SerializeField] private TMP_Text modifierLabel, durationLabel, rewardLabel, difficultyLabel;

    internal Button Launch => launch;

    // The original surface map still supplies its own paper, typeface and material.
    internal static SurfaceRouteCard CreateDefault(RectTransform parent, TMP_FontAsset font, Material textMaterial,
        TMP_FontAsset display, Sprite slip)
    {
        var rect = Rect("Route briefing", parent, Vector2.zero, new Vector2(Width, Height));
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, .5f);
        rect.anchoredPosition = new Vector2(-46f, -12f);
        var card = rect.gameObject.AddComponent<SurfaceRouteCard>();
        card.BuildDefault(rect, font, textMaterial, display, slip);
        return card;
    }

    private void BuildDefault(RectTransform rect, TMP_FontAsset font, Material textMaterial, TMP_FontAsset display,
        Sprite slip)
    {
        panel = rect.gameObject.AddComponent<Image>();
        panel.sprite = slip;

        title = Display("Node title", rect, display, 34f, 28f, 295f, 58f, 31f);
        modifierLabel = Text("Modifier label", rect, 34f, 276f, 444f, 35f, 23f, LabelInk);
        modifier = Text("Modifier value", rect, 34f, 312f, 444f, 58f, 29f, Ink, true);
        durationLabel = Text("Duration label", rect, 34f, 218f, 444f, 36f, 23f, LabelInk);
        duration = Display("Duration value", rect, display, 34f, 160f, 444f, 58f, 42f);
        rewardLabel = Text("Reward label", rect, 34f, 395f, 444f, 32f, 23f, LabelInk);
        reward = Text("Reward value", rect, 34f, 427f, 444f, 48f, 22f, Ink, true);
        reward.textWrappingMode = TextWrappingModes.Normal;
        difficultyLabel = Text("Difficulty label", rect, 34f, 92f, 204f, 40f, 23f, LabelInk);
        difficulty = Text("Difficulty value", rect, 235f, 92f, 243f, 40f, 26f, Ink, true);
        difficulty.alignment = TextAlignmentOptions.MidlineRight;

        var button = Rect("Route confirm", rect, new Vector2(8f, 493f), new Vector2(Width - 16f, 82f));
        var face = button.gameObject.AddComponent<SurfaceMapPlate>();
        face.color = SurfaceRoutePresentation.Signal;
        launch = button.gameObject.AddComponent<Button>();
        launch.targetGraphic = face;
        action = Display("Label", button, display, 12f, 0f, button.sizeDelta.x - 24f, button.sizeDelta.y, 23f);
        action.alignment = TextAlignmentOptions.Center;

        TMP_Text Text(string name, RectTransform parent, float x, float y, float width, float height, float size,
            Color tint, bool bold = false)
        {
            var text = Subject42UIStyle.Text(Rect(name, parent, new Vector2(x, y), new Vector2(width, height)), font, textMaterial, size, tint, bold);
            text.enableAutoSizing = true;
            text.fontSizeMax = size;
            text.fontSizeMin = 18f;
            return text;
        }
    }

    internal void Show(RouteNode node, bool canLaunch, bool useSignalColors)
    {
        panel.gameObject.SetActive(node != null);
        if (node == null) return;

        panel.raycastTarget = canLaunch;
        launch.gameObject.SetActive(canLaunch);
        action.text = L("route.confirm");
        // SectorNumber is the route column. The local sector slot is the node's row.
        title.text = F("route.node.name", node.Row + 1);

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
        difficulty.color = useSignalColors ? SignalFor(node.Difficulty) :
            node.Difficulty == RouteDifficulty.Hard ? new Color32(154, 48, 29, 255) : Ink;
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

    private static TMP_Text Display(string name, RectTransform parent, TMP_FontAsset display,
        float x, float y, float width, float height, float size) =>
        Subject42UIStyle.Text(Rect(name, parent, new Vector2(x, y), new Vector2(width, height)), display, null, size, Ink);

    private static RectTransform Rect(string name, RectTransform parent, Vector2 offset, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = size;
        rect.anchoredPosition = new Vector2(offset.x, -offset.y);
        return rect;
    }

    private static string SentenceCase(string value) => value.Length < 2
        ? value
        : value.Substring(0, 1) + value.Substring(1).ToLowerInvariant();

    private static string L(string key) => SurfaceMapBriefing.Text(key);
    private static string F(string key, params object[] args) => SurfaceMapBriefing.Format(key, args);
}
