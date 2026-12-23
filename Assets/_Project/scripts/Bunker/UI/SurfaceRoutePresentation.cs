using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Subject42UITheme;

public sealed class SurfaceRoutePresentation : MonoBehaviour
{
    private const float LocationSpacing = 310f;
    private const int PreviewColumns = 3;
    private enum Intel { Hidden, Preview, Surveyed }
    internal static readonly Color32 Signal = new(0xff, 0xc4, 0x4f, 255);

    [Header("Route controls")]
    [SerializeField] private TMP_Text mapTitle, header, goldLabel, alternateLabel;
    [SerializeField] private RunPressureMeter pressureMeter;
    [SerializeField] private SurfaceRouteCard card;
    [SerializeField] private Button back, alternateButton;
    [SerializeField] private TMP_Text pressureLabel;

    [Header("Map layer")]
    [SerializeField] private Color terrainTint = Color.white;
    [SerializeField] private RectTransform mapLayer, landmarks;
    [SerializeField] private SurfaceRouteRoads roads;
    [SerializeField] private TMP_Text bunkerLabel, bossLabel;
    [SerializeField] private Image characterMarker, bossSite;
    [SerializeField] private SurfaceMapPlate bossPlate;
    [SerializeField] private SurfaceMapGlyph bossIcon;

    [Header("Node prefabs")]
    [SerializeField] private SurfaceRouteNode availableNode, previewNode, clearedNode, hiddenNode;
    [SerializeField] private Sprite relay, condenser, furnace;

    private RectTransform root, graph;
    private SurfaceMapFog fog;
    private SurfaceMapNavigation navigation;
    private readonly Dictionary<RouteNode, (SurfaceRouteNode view, int road)> pins = new();
    private readonly Dictionary<RouteNode, List<int>> branchRoads = new();
    private readonly List<Vector2> clearings = new();
    private readonly List<(Vector2 from, Vector2 to)> surveyedRoads = new();
    private readonly List<Vector2> outlooks = new();

    private IReadOnlyList<RouteNode> available;
    private Func<RouteNode, bool> confirm;
    private string alternateKey;
    private int runGold;
    private int displayedLevel;
    private RouteNode selected, inspected;

    internal void Initialize(RectTransform root, RectTransform graph, RectTransform terrain,
        SurfaceMapNavigation navigation, SurfaceMapFog fog, Sprite contour)
    {
        this.root = root;
        this.graph = graph;
        this.navigation = navigation;
        this.fog = fog;
        navigation.ScrollAlongRoute = true;
        // The map follows pan and zoom. The controls and briefing stay in screen space.
        mapLayer.SetParent(graph, false);

        float right = Position(RunRoute.TotalSectors + 1, 1).x + 1100f;
        terrain.anchoredPosition = new Vector2((right - 1000f) / 2f, 0f);
        terrain.sizeDelta = new Vector2(right + 1000f, 2100f);
        var ground = terrain.GetComponent<Image>();
        ground.type = Image.Type.Tiled;
        ground.sprite = contour;
        ground.color = terrainTint;

        roads.rectTransform.sizeDelta = new Vector2(right * 2f, 1040f);
        card.Launch.onClick.AddListener(() =>
        {
            if (selected != null && confirm?.Invoke(selected) == true)
                AudioService.Instance?.Play(AudioCueId.UIConfirm);
        });
    }

    internal void Show(RunRouteGraph route, IReadOnlyList<RouteNode> path, IReadOnlyList<RouteNode> available,
        Func<RouteNode, bool> confirm, Action close, Action alternate, string alternateKey,
        CharacterData character)
    {
        this.available = available;
        this.confirm = confirm;
        this.alternateKey = alternateKey;
        displayedLevel = available[0].SectorNumber;
        selected = inspected = null;
        card.Show(null, false);
        Bind(back, close);
        Bind(alternateButton, alternate);
        foreach (Transform old in landmarks)
        {
            old.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(old.gameObject);
        }
        pins.Clear();
        branchRoads.Clear();
        clearings.Clear();
        surveyedRoads.Clear();
        outlooks.Clear();
        roads.Clear();

        Vector2 bunker = Position(0, 1);
        clearings.Add(bunker);
        RouteNode last = null;
        var travelled = new HashSet<(RouteNode from, RouteNode to)>();
        var visited = new HashSet<RouteNode>(path);
        var reachable = new HashSet<RouteNode>(available);
        var incoming = new Dictionary<RouteNode, int>();
        int column = available[0].SectorNumber;
        foreach (var node in path)
        {
            travelled.Add((last, node));
            last = node;
        }

        foreach (var entry in route.Entries) DrawRoad(null, entry);
        for (int sector = 1; sector <= RunRoute.TotalSectors; sector++)
            foreach (var node in route.NodesAt(sector))
                foreach (var next in node.Next) DrawRoad(node, next);

        for (int sector = 1; sector <= RunRoute.TotalSectors; sector++)
        {
            Intel intel = RevealAt(sector, column);
            foreach (var node in route.NodesAt(sector))
            {
                bool cleared = visited.Contains(node);
                bool enter = reachable.Contains(node);
                if (cleared || enter) clearings.Add(Position(node));
                else if (intel == Intel.Preview || sector == column) outlooks.Add(Position(node));
                AddPin(node, intel, cleared, enter, incoming.TryGetValue(node, out int road) ? road : -1);
            }
        }

        int bossColumn = RunRoute.TotalSectors + 1;
        Vector2 boss = Position(bossColumn, 1);
        bool bossRevealed = RevealAt(bossColumn, column) != Intel.Hidden;
        foreach (var node in route.NodesAt(RunRoute.FinalSector))
        {
            int road = roads.Add(Position(node), boss,
                bossRevealed ? SurfaceRouteRoads.State.Ahead : SurfaceRouteRoads.State.Uncharted);
            RecordBranch(node, road);
        }
        if (bossRevealed) outlooks.Add(boss);
        bossSite.rectTransform.anchoredPosition = boss;
        bossSite.color = bossRevealed ? SecondaryText : Border;
        bossPlate.color = bossRevealed ? Coral : Border;
        bossIcon.color = bossRevealed ? SurfaceMapGlyph.Tint(SurfaceMapMeaning.Boss) : SecondaryText;
        bossLabel.color = bossRevealed ? PrimaryText : SecondaryText;

        Vector2 current = last == null ? bunker : Position(last);
        Vector2 markerOffset = path.Count == 0 ? new Vector2(-67f, -4f) : new Vector2(-3f, -82f);
        characterMarker.rectTransform.anchoredPosition = current + markerOffset;
        SetCharacter(character);

        Canvas.ForceUpdateCanvases();
        var size = root.rect.size;
        transform.localScale = Vector3.one * Mathf.Min(size.x / 1600f, size.y / 900f);
        float zoom = Mathf.Clamp(Mathf.Min(size.x / 1800f, size.y / 1000f), SurfaceMapNavigation.MinZoom, 1.15f);
        float focus = Position(available[0]).x + LocationSpacing;
        navigation.SetBounds(Rect.MinMaxRect(-570f, -510f, boss.x + 830f, 510f),
            new Vector2(focus, 0f));
        graph.localScale = Vector3.one * zoom;
        graph.anchoredPosition = new Vector2(-focus, -10f) * zoom;
        navigation.Pan(Vector2.zero);
        fog.Reveal(clearings, surveyedRoads, outlooks);
        fog.canvasRenderer.SetAlpha(.58f);
        roads.SetVerticesDirty();
        RefreshText();

        void DrawRoad(RouteNode from, RouteNode to)
        {
            bool onPath = travelled.Contains((from, to));
            bool enter = from == last && reachable.Contains(to);
            var state = onPath ? SurfaceRouteRoads.State.Travelled : enter ? SurfaceRouteRoads.State.Open :
                RevealAt(to.SectorNumber, column) == Intel.Hidden ? SurfaceRouteRoads.State.Uncharted :
                to.SectorNumber > column ? SurfaceRouteRoads.State.Ahead : SurfaceRouteRoads.State.Missed;
            int road = roads.Add(from == null ? bunker : Position(from), Position(to), state,
                onPath || enter ? surveyedRoads : null);
            if (enter) incoming.Add(to, road);
            RecordBranch(from, road);
        }

        void RecordBranch(RouteNode from, int road)
        {
            if (from == null || !reachable.Contains(from)) return;
            if (!branchRoads.TryGetValue(from, out var branches)) branchRoads.Add(from, branches = new List<int>());
            branches.Add(road);
        }
    }

    private static Intel RevealAt(int sector, int column) => sector <= column ? Intel.Surveyed :
        sector <= column + PreviewColumns ? Intel.Preview : Intel.Hidden;

    internal void SetCharacter(CharacterData character)
    {
        characterMarker.sprite = character?.GameplayIcon;
        characterMarker.enabled = characterMarker.sprite != null;
    }

    internal void SetRunStatus(int gold, float pressure)
    {
        runGold = gold;
        pressureMeter.SetValue(pressure);
        RefreshRunStatus();
    }

    private void RefreshRunStatus()
    {
        goldLabel.text = F("route.gold", Tint(runGold, PrimaryText));
    }

    private static void Bind(Button button, Action action)
    {
        button.onClick.RemoveAllListeners();
        button.gameObject.SetActive(action != null);
        if (action != null) button.onClick.AddListener(() => action());
    }

    private void AddPin(RouteNode node, Intel intel, bool cleared, bool canSelect, int road)
    {
        bool hidden = intel == Intel.Hidden;
        var template = canSelect ? availableNode : cleared ? clearedNode : hidden ? hiddenNode : previewNode;
        var pin = Instantiate(template, landmarks, false);
        ((RectTransform)pin.transform).anchoredPosition = Position(node);
        pin.Bind(node, node.Difficulty switch
        {
            RouteDifficulty.Easy => relay,
            RouteDifficulty.Hard => furnace,
            _ => condenser
        });
        if (hidden) return;
        if (canSelect)
        {
            pins.Add(node, (pin, road));
            pin.button.onClick.AddListener(() => Select(node));
            return;
        }
        pin.preview.HoverChanged = over =>
        {
            if (over) inspected = node;
            else if (inspected == node) inspected = null;
            RefreshText();
        };
    }

    private void Select(RouteNode node)
    {
        selected = node;
        inspected = null;
        var pin = pins[node];
        branchRoads.TryGetValue(node, out var branches);
        roads.Select(pin.road, branches);
        RefreshText();
    }

    internal void RefreshText()
    {
        if (displayedLevel == 0) return;
        mapTitle.text = L("route.surface");
        header.text = F("route.stage.name", displayedLevel, RunRoute.LevelCount);
        if (pressureLabel != null) pressureLabel.text = F("route.pressure", string.Empty).TrimEnd();
        RefreshRunStatus();
        bunkerLabel.text = L("map.home");
        bossLabel.text = L("route.node.boss");
        if (alternateKey != null) alternateLabel.text = L(alternateKey);
        foreach (var (node, pin) in pins)
            pin.view.Refresh(node, node == selected);

        card.Show(inspected ?? selected, inspected == null);
    }

    private static string Tint(object value, Color color) =>
        $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{value}</color>";

    private static string L(string key) => SurfaceMapBriefing.Text(key);
    private static string F(string key, params object[] args) => SurfaceMapBriefing.Format(key, args);

    private static Vector2 Position(RouteNode node) => Position(node.SectorNumber, node.Row, node.RowCount);
    private static Vector2 Position(int level, int row, int rows = 3)
    {
        float x = level * LocationSpacing;
        float terrainOffset = level == 0 ? 0f : Mathf.Round(Mathf.Sin(level * 1.25f) * 4f) * 4f;
        float spacing = Mathf.Min(219f, 478f / Mathf.Max(1, rows - 1));
        return new Vector2(x, ((rows - 1) * .5f - row) * spacing + terrainOffset);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal bool ConfirmFirst()
    {
        if (available == null || available.Count == 0) return false;
        Select(available[0]);
        return confirm?.Invoke(selected) == true;
    }
#endif
}
