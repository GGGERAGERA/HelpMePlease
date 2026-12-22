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
    internal static readonly Color32 Panel = new(0x15, 0x1e, 0x23, 255);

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
    private TMP_Text fontSource;
    private Sprite ruins;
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

    internal static SurfaceRoutePresentation CreateDefault(RectTransform root, TMP_Text details,
        TMP_FontAsset cardFont, Material cardTextMaterial, Sprite slip, Sprite bunker,
        SurfaceMapView.LocationIcon[] icons)
    {
        var chrome = CreateRect("Route controls", root, Vector2.zero, new Vector2(1600f, 900f));
        var view = chrome.gameObject.AddComponent<SurfaceRoutePresentation>();
        view.fontSource = details;
        view.ruins = FindArt(SurfaceLocationFamily.Ruins);
        view.BuildControls(chrome, cardFont, cardTextMaterial, slip);
        view.BuildMap(chrome, bunker, FindArt(SurfaceLocationFamily.Technogenic));
        return view;

        Sprite FindArt(SurfaceLocationFamily family) => Array.Find(icons, icon => icon.Family == family)?.Sprite;
    }

    internal void Initialize(RectTransform root, RectTransform graph, RectTransform terrain,
        SurfaceMapNavigation navigation, SurfaceMapFog fog, Sprite contour, bool metro)
    {
        this.root = root;
        this.graph = graph;
        this.navigation = navigation;
        this.fog = fog;
        navigation.ScrollAlongRoute = true;
        // The map follows pan and zoom. The controls and briefing stay in screen space.
        mapLayer.SetParent(graph, false);
        roads.Metro = metro;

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
        card.Show(null, false, roads.Metro);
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
        if (roads.Metro) fog.canvasRenderer.SetAlpha(.58f);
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
        SurfaceRouteNode pin;
        if (roads.Metro)
        {
            var template = canSelect ? availableNode : cleared ? clearedNode : hidden ? hiddenNode : previewNode;
            pin = Instantiate(template, landmarks, false);
        }
        else
        {
            pin = BuildDefaultNode(canSelect, cleared, hidden);
        }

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

        card.Show(inspected ?? selected, inspected == null, roads.Metro);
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

    // Construction for the original surface map. Prefab-backed maps skip these builders.
    private void BuildControls(RectTransform chrome, TMP_FontAsset cardFont, Material cardTextMaterial, Sprite slip)
    {
        var heading = Plate("Route stage HUD", chrome, new Vector2(0f, 373f), new Vector2(1510f, 95f), Panel);
        Plate("Subject plate", heading.rectTransform, new Vector2(-704f, 0f), new Vector2(100f, 95f), Signal);
        Label("Subject", heading.rectTransform, new Vector2(-704f, 0f), new Vector2(98f, 59f), 37f, Panel, true).text = "42";
        mapTitle = Label("Route title", heading.rectTransform, new Vector2(-358f, 0f), new Vector2(540f, 58f), 36f, PrimaryText);
        header = Label("Route stage name", heading.rectTransform, new Vector2(488f, 0f), new Vector2(344f, 42f), 26f, Signal, true);
        header.textWrappingMode = TextWrappingModes.NoWrap;
        header.enableAutoSizing = true;
        header.fontSizeMin = 20f;
        header.fontSizeMax = 30f;
        var wallet = Plate("Route gold HUD", chrome, new Vector2(-630f, -381f), new Vector2(248f, 58f), Panel);
        CreateRect("Coin", wallet.rectTransform, new Vector2(-99f, 0f), new Vector2(23f, 23f))
            .gameObject.AddComponent<SurfaceMapGlyph>().Show(SurfaceMapMeaning.Reward);
        goldLabel = Label("Route gold", wallet.rectTransform, new Vector2(17f, 0f), new Vector2(190f, 36f), 18f, Signal);
        goldLabel.textWrappingMode = TextWrappingModes.NoWrap;
        goldLabel.enableAutoSizing = true;
        goldLabel.fontSizeMin = 12f;
        goldLabel.fontSizeMax = 18f;
        var pressure = Plate("Route pressure HUD", chrome, new Vector2(-343f, -381f), new Vector2(298f, 58f), Panel);
        pressureMeter = RunPressureMeter.Create(pressure.rectTransform, cardFont,
            new Vector2(260f, 40f), "Route pressure");
        back = Control("Route close", chrome, new Vector2(701f, 373f), new Vector2(66f, 58f), "X", out _);
        alternateButton = Control("Route variant", chrome, new Vector2(498f, -381f), new Vector2(512f, 58f), "", out alternateLabel);
        alternateLabel.enableAutoSizing = true;
        alternateLabel.fontSizeMin = 14f;
        alternateLabel.fontSizeMax = 20f;

        card = SurfaceRouteCard.CreateDefault(chrome, cardFont, cardTextMaterial, fontSource.font, slip);
    }

    private void BuildMap(RectTransform parent, Sprite bunker, Sprite boss)
    {
        mapLayer = CreateRect("Route map", parent, Vector2.zero, Vector2.one);
        var roadRoot = CreateRect("Roads", mapLayer, Vector2.zero, Vector2.one);
        roads = roadRoot.gameObject.AddComponent<SurfaceRouteRoads>();
        roads.raycastTarget = false;
        var start = Artwork("Bunker", mapLayer, bunker, 174f);
        bunkerLabel = Label("Bunker label", start, new Vector2(0f, -61f), new Vector2(190f, 32f), 23f, PrimaryText, true);
        landmarks = CreateRect("Route landmarks", mapLayer, Vector2.zero, Vector2.one);
        var end = Artwork("Final boss", mapLayer, boss, 168f);
        bossSite = end.GetComponent<Image>();
        bossPlate = Frame("Boss marker", end, Vector2.zero, new Vector2(74f, 68f), Border, Background, 5f);
        bossIcon = CreateRect("Boss icon", bossPlate.rectTransform, Vector2.zero, new Vector2(42f, 42f))
            .gameObject.AddComponent<SurfaceMapGlyph>();
        bossIcon.Show(SurfaceMapMeaning.Boss);
        bossLabel = Label("Boss label", end, new Vector2(0f, -63f), new Vector2(310f, 36f), 20f, SecondaryText, true);
        characterMarker = Artwork("Route character", mapLayer, null, 102f).GetComponent<Image>();
    }

    private SurfaceRouteNode BuildDefaultNode(bool canSelect, bool cleared, bool hidden)
    {
        var site = Artwork("Site", landmarks, ruins, 149f);
        site.GetComponent<Image>().color = canSelect ? Color.white : hidden ? Border : SecondaryText;
        var pin = site.gameObject.AddComponent<SurfaceRouteNode>();
        if (canSelect)
        {
            pin.selection = Frame("Route selection outline", site, Vector2.zero,
                new Vector2(235f, 144f), Signal, Background, 4f);
        }
        Vector2 size = canSelect ? new Vector2(216f, 125f) : new Vector2(68f, 64f);
        pin.badge = Plate("Location", site, Vector2.zero, size, cleared ? Green : canSelect ? SecondaryText : Border);
        var parent = pin.badge.rectTransform;
        pin.face = Plate("Inset", parent, Vector2.zero, size - Vector2.one * 8f, Background);
        pin.face.Cut = 4;
        pin.symbol = CreateRect("Route status", parent, canSelect ? new Vector2(-74f, 20f) : Vector2.zero,
            Vector2.one * (canSelect ? 27f : 38f)).gameObject.AddComponent<SurfaceMapGlyph>();
        pin.symbol.Show(cleared ? SurfaceMapMeaning.Cleared :
            hidden ? SurfaceMapMeaning.Expedition : SurfaceMapMeaning.Combat);
        if (!cleared && !canSelect) pin.symbol.color = SecondaryText;
        if (hidden) return pin;
        pin.badge.raycastTarget = true;
        if (!canSelect)
        {
            pin.preview = parent.gameObject.AddComponent<SurfaceMapNodeFeedback>();
            return pin;
        }
        pin.duration = Label("Travel time", parent, new Vector2(20f, 20f), new Vector2(145f, 56f),
            31f, PrimaryText, true);
        pin.difficulty = Label("Risk", parent, new Vector2(0f, -27f), new Vector2(195f, 37f),
            20f, PrimaryText, true);
        var button = parent.gameObject.AddComponent<Button>();
        button.targetGraphic = pin.badge;
        var colors = button.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        pin.button = button;
        return pin;
    }

    private static RectTransform Artwork(string name, RectTransform parent, Sprite sprite, float size)
    {
        var rect = CreateRect(name, parent, Vector2.zero, new Vector2(size, size));
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.enabled = sprite != null;
        image.raycastTarget = false;
        image.preserveAspect = true;
        return rect;
    }

    private static readonly Vector2 Middle = new(.5f, .5f);
    private static RectTransform CreateRect(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Middle;
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        return rect;
    }

    private static SurfaceMapPlate Plate(string name, RectTransform parent, Vector2 pos, Vector2 size, Color color)
    {
        var plate = CreateRect(name, parent, pos, size).gameObject.AddComponent<SurfaceMapPlate>();
        plate.color = color;
        plate.raycastTarget = false;
        return plate;
    }

    private static SurfaceMapPlate Frame(string name, RectTransform parent, Vector2 pos, Vector2 size,
        Color border, Color fill, float width = 2f)
    {
        var frame = Plate(name, parent, pos, size, border);
        var inset = Plate("Inset", frame.rectTransform, Vector2.zero, size - Vector2.one * (width * 2f), fill);
        inset.Cut = Mathf.Max(0f, frame.Cut - width);
        return frame;
    }

    private TMP_Text Label(string name, RectTransform parent, Vector2 pos, Vector2 size, float pointSize, Color color,
        bool center = false)
    {
        var label = CreateRect(name, parent, pos, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = fontSource.font;
        label.fontSharedMaterial = fontSource.fontSharedMaterial;
        label.color = color;
        label.fontSize = pointSize;
        label.raycastTarget = false;
        label.alignment = center ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        return label;
    }

    private Button Control(string name, RectTransform parent, Vector2 pos, Vector2 size, string title, out TMP_Text label)
    {
        var plate = Frame(name, parent, pos, size, Border, Surface);
        var button = plate.gameObject.AddComponent<Button>();
        button.targetGraphic = plate;
        plate.raycastTarget = true;
        label = Label("Label", plate.rectTransform, Vector2.zero, size - new Vector2(12f, 4f), 22f, PrimaryText, true);
        label.text = title;
        return button;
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
