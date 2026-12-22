using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Subject42UITheme;

internal sealed class SurfaceRoutePresentation
{
    private const float LocationSpacing = 310f;
    private const int PreviewColumns = 3;
    private enum Intel { Hidden, Preview, Surveyed }
    private readonly RectTransform root, graph, landmarks;
    private readonly SurfaceMapFog fog;
    private readonly SurfaceMapNavigation navigation;
    internal static readonly Color32 Signal = new(0xff, 0xc4, 0x4f, 255);
    private static readonly Color32 Panel = new(0x15, 0x1e, 0x23, 255);
    private readonly TMP_Text fontSource, mapTitle, header, goldLabel, alternateLabel;
    private readonly RunPressureMeter pressureMeter;
    private readonly RectTransform chrome;
    private readonly SurfaceRouteCard card;
    private readonly Button back, alternateButton;
    private readonly SurfaceRouteRoads roads;
    private readonly Sprite bunkerSprite;
    private readonly SurfaceMapView.DispatchArtwork dispatch;
    private readonly SurfaceMapPlate[] stops;
    private static readonly Color32 Mint = new(0x54, 0xee, 0xd5, 255);
    private static readonly Color32 Midnight = new(0x0d, 0x18, 0x2a, 255);
    private readonly SurfaceMapView.LocationIcon[] siteIcons;
    private readonly Dictionary<RouteNode, (Graphic selection, int road, SurfaceMapPlate face,
        SurfaceMapGlyph symbol, TMP_Text duration, TMP_Text difficulty)> pins = new();
    private readonly Dictionary<RouteNode, List<int>> branchRoads = new();
    private readonly List<Vector2> clearings = new();
    private readonly List<(Vector2 from, Vector2 to)> surveyedRoads = new();
    private readonly List<Vector2> outlooks = new();
    private TMP_Text bunkerLabel, bossLabel;
    private Image characterMarker;

    private IReadOnlyList<RouteNode> available;
    private Func<RouteNode, bool> confirm;
    private string alternateKey;
    private int runGold;
    private int displayedLevel;
    private RouteNode selected, inspected;

    internal SurfaceRoutePresentation(RectTransform root, RectTransform graph, RectTransform terrain,
        SurfaceMapNavigation navigation, SurfaceMapFog fog, TMP_Text fontSource, TMP_FontAsset cardFont,
        Material cardTextMaterial, Sprite bunkerSprite, SurfaceMapView.LocationIcon[] siteIcons,
        Sprite contour, Sprite slip, Sprite bezel, SurfaceMapView.DispatchArtwork dispatch)
    {
        this.root = root;
        this.graph = graph;
        this.navigation = navigation;
        this.fog = fog;
        this.fontSource = fontSource;
        this.bunkerSprite = bunkerSprite;
        this.siteIcons = siteIcons;
        this.dispatch = dispatch;
        navigation.ScrollAlongRoute = true;

        float right = Position(RunRoute.TotalSectors + 1, 1).x + 1100f;
        terrain.anchoredPosition = new Vector2((right - 1000f) / 2f, 0f);
        terrain.sizeDelta = new Vector2(right + 1000f, 2100f);
        var ground = terrain.GetComponent<Image>();
        ground.type = Image.Type.Tiled;
        ground.sprite = contour;
        ground.color = Color.white;

        landmarks = CreateRect("Route landmarks", graph, Vector2.zero, Vector2.one);
        var roadRoot = CreateRect("Roads", graph, Vector2.zero, new Vector2(right * 2f, 1040f));
        roadRoot.SetSiblingIndex(landmarks.GetSiblingIndex());
        roads = roadRoot.gameObject.AddComponent<SurfaceRouteRoads>();
        roads.raycastTarget = false;
        roads.Metro = dispatch != null;

        chrome = CreateRect("Route controls", root, Vector2.zero, new Vector2(1600f, 900f));
        var heading = Plate("Route stage HUD", chrome, new Vector2(0f, 373f), new Vector2(1510f, 95f), Panel);
        AddBezel(heading, bezel);
        if (dispatch != null)
        {
            // These are the five combat columns, independent of which node is inspected.
            stops = new SurfaceMapPlate[RunRoute.LevelCount];
            var rail = Plate("Progress rail", heading.rectTransform, new Vector2(102f, 0f),
                new Vector2(70f * (stops.Length - 1), 6f), Border);
            for (int i = 0; i < stops.Length; i++)
            {
                var pos = new Vector2(70f * (i - (stops.Length - 1) * .5f), 0);
                var stop = Plate("Stop", rail.rectTransform, pos, new Vector2(30f, 30f), Midnight);
                stops[i] = Plate("Light", stop.rectTransform, Vector2.zero, Vector2.one * 20f, Border);
            }
        }
        Plate("Subject plate", heading.rectTransform, new Vector2(-704f, 0f), new Vector2(100f, 95f), Signal);
        Label("Subject", heading.rectTransform, new Vector2(-704f, 0f), new Vector2(98f, 59f), 37f, Panel, true).text = "42";
        mapTitle = Label("Route title", heading.rectTransform, new Vector2(-358f, 0f), new Vector2(540f, 58f), 36f, PrimaryText);
        header = Label("Route stage name", heading.rectTransform, new Vector2(488f, 0f), new Vector2(344f, 42f), 26f, Signal, true);
        header.textWrappingMode = TextWrappingModes.NoWrap;
        header.enableAutoSizing = true;
        header.fontSizeMin = 20f;
        header.fontSizeMax = 30f;
        var wallet = Plate("Route gold HUD", chrome, new Vector2(-630f, -381f), new Vector2(248f, 58f), Panel);
        AddBezel(wallet, bezel);
        CreateRect("Coin", wallet.rectTransform, new Vector2(-99f, 0f), new Vector2(23f, 23f))
            .gameObject.AddComponent<SurfaceMapGlyph>().Show(SurfaceMapMeaning.Reward);
        goldLabel = Label("Route gold", wallet.rectTransform, new Vector2(17f, 0f), new Vector2(190f, 36f), 18f, Signal);
        goldLabel.textWrappingMode = TextWrappingModes.NoWrap;
        goldLabel.enableAutoSizing = true;
        goldLabel.fontSizeMin = 12f;
        goldLabel.fontSizeMax = 18f;
        var pressure = Plate("Route pressure HUD", chrome, new Vector2(-343f, -381f), new Vector2(298f, 58f), Panel);
        AddBezel(pressure, bezel);
        pressureMeter = RunPressureMeter.Create(pressure.rectTransform, cardFont,
            new Vector2(260f, 40f), "Route pressure");
        back = Control("Route close", chrome, new Vector2(701f, 373f), new Vector2(66f, 58f), "X", out _);
        alternateButton = Control("Route variant", chrome, new Vector2(498f, -381f), new Vector2(512f, 58f), "", out alternateLabel);
        alternateLabel.enableAutoSizing = true;
        alternateLabel.fontSizeMin = 14f;
        alternateLabel.fontSizeMax = 20f;

        card = new SurfaceRouteCard(chrome, cardFont, cardTextMaterial, fontSource.font, slip, dispatch?.depart);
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
        if (stops != null)
            for (int i = 0; i < stops.Length; i++)
            {
                bool here = i + 1 == displayedLevel;
                stops[i].color = here ? Signal : i < displayedLevel ? Mint : Border;
                stops[i].rectTransform.sizeDelta = Vector2.one * (here ? 30f : 20f);
            }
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
        var start = Artwork("Bunker", bunker, bunkerSprite, 174f, Color.white);
        bunkerLabel = Label("Bunker label", start, new Vector2(0f, -61f), new Vector2(190f, 32f), 23f, PrimaryText, true);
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
        var bossSite = Artwork("Final boss", boss, FindArt(SurfaceLocationFamily.Technogenic), 168f,
            bossRevealed ? SecondaryText : Border);
        var bossPlate = Frame("Boss marker", bossSite, Vector2.zero, new Vector2(74f, 68f),
            bossRevealed ? Coral : Border, Background, 5f);
        var bossIcon = CreateRect("Boss icon", bossPlate.rectTransform, Vector2.zero, new Vector2(42f, 42f))
            .gameObject.AddComponent<SurfaceMapGlyph>();
        bossIcon.Show(SurfaceMapMeaning.Boss);
        if (!bossRevealed) bossIcon.color = SecondaryText;
        bossLabel = Label("Boss label", bossSite, new Vector2(0f, -63f), new Vector2(310f, 36f), 20f,
            bossRevealed ? PrimaryText : SecondaryText, true);

        Vector2 current = last == null ? bunker : Position(last);
        Vector2 markerOffset = path.Count == 0 ? new Vector2(-67f, -4f) : new Vector2(-3f, -82f);
        characterMarker = Artwork("Route character", current + markerOffset, character?.GameplayIcon,
            102f, Color.white).GetComponent<Image>();

        Canvas.ForceUpdateCanvases();
        var size = root.rect.size;
        chrome.localScale = Vector3.one * Mathf.Min(size.x / 1600f, size.y / 900f);
        float zoom = Mathf.Clamp(Mathf.Min(size.x / 1800f, size.y / 1000f), SurfaceMapNavigation.MinZoom, 1.15f);
        float focus = Position(available[0]).x + LocationSpacing;
        navigation.SetBounds(Rect.MinMaxRect(-570f, -510f, boss.x + 830f, 510f),
            new Vector2(focus, 0f));
        graph.localScale = Vector3.one * zoom;
        graph.anchoredPosition = new Vector2(-focus, -10f) * zoom;
        navigation.Pan(Vector2.zero);
        fog.Reveal(clearings, surveyedRoads, outlooks);
        if (dispatch != null) fog.canvasRenderer.SetAlpha(.58f);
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
        if (characterMarker == null) return;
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
        var pos = Position(node);
        Color accent = cleared ? Green : canSelect ? SecondaryText : Border;
        bool metro = dispatch != null;
        if (metro) accent = canSelect || cleared ? Mint : new Color32(68, 109, 136, 255);
        var site = Artwork("Site", pos, metro ? null : FindArt(SurfaceLocationFamily.Ruins), 149f,
            canSelect ? Color.white : intel == Intel.Hidden ? Border : SecondaryText);
        SurfaceMapPlate selection = null;
        if (canSelect)
        {
            selection = Frame("Route selection outline", site, Vector2.zero,
                metro ? new Vector2(266f, 164f) : new Vector2(235f, 144f), Signal, Background, 4f);
            selection.gameObject.SetActive(false);
        }
        Vector2 size = canSelect ? new Vector2(216f, 125f) : new Vector2(68f, 64f);
        bool illustrate = metro && intel != Intel.Hidden && !cleared;
        if (illustrate) size = canSelect ? new Vector2(246f, 144f) : new Vector2(96f, 84f);
        var badge = Plate($"Route location {node.SectorNumber}-{node.Row + 1}", site, Vector2.zero, size, accent);
        var face = Plate("Inset", badge.rectTransform, Vector2.zero, size - Vector2.one * 8f, Background);
        face.Cut = 4;
        if (illustrate)
        {
            face.color = Midnight;
            var art = CreateRect("Station", badge.rectTransform, canSelect ? new Vector2(-68f, 17f) : Vector2.zero,
                canSelect ? new Vector2(100f, 81f) : new Vector2(82f, 66f)).gameObject.AddComponent<Image>();
            art.sprite = dispatch.Site(node.Difficulty);
            art.raycastTarget = false;
            if (!canSelect) art.color = SecondaryText;
        }
        var symbol = CreateRect("Route status", badge.rectTransform, canSelect ? new Vector2(-74f, 20f) : Vector2.zero,
            Vector2.one * (canSelect ? 27f : 38f))
            .gameObject.AddComponent<SurfaceMapGlyph>();
        symbol.Show(cleared ? SurfaceMapMeaning.Cleared :
            intel == Intel.Hidden ? SurfaceMapMeaning.Expedition : SurfaceMapMeaning.Combat);
        if (illustrate)
        {
            symbol.rectTransform.anchoredPosition = canSelect ? new Vector2(-94f, -39f) : new Vector2(30f, -24f);
            symbol.rectTransform.sizeDelta = Vector2.one * (canSelect ? 20f : 16f);
        }
        if (!cleared && !canSelect) symbol.color = SecondaryText;
        if (intel == Intel.Hidden) return;
        badge.raycastTarget = true;
        if (!canSelect)
        {
            badge.gameObject.AddComponent<SurfaceMapNodeFeedback>().HoverChanged = over =>
            {
                if (over) inspected = node;
                else if (inspected == node) inspected = null;
                RefreshText();
            };
            return;
        }
        var duration = Label("Travel time", badge.rectTransform, new Vector2(20f, 20f), new Vector2(145f, 56f),
            31f, PrimaryText, true);
        var difficulty = Label("Risk", badge.rectTransform, new Vector2(0f, -27f), new Vector2(195f, 37f),
            20f, PrimaryText, true);
        if (metro)
        {
            duration.rectTransform.anchoredPosition = new Vector2(49f, 15f);
            difficulty.rectTransform.anchoredPosition = new Vector2(12f, -38f);
            Plate("Divider", badge.rectTransform, new Vector2(0f, -16f), new Vector2(205f, 2f), Border);
        }
        pins.Add(node, (selection, road, face, symbol, duration, difficulty));
        var button = badge.gameObject.AddComponent<Button>();
        button.targetGraphic = badge;
        var colors = button.colors;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => Select(node));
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
        RefreshRunStatus();
        bunkerLabel.text = L("map.home");
        if (bossLabel != null) bossLabel.text = L("route.node.boss");
        if (alternateKey != null) alternateLabel.text = L(alternateKey);
        foreach (var (node, pin) in pins)
        {
            bool active = node == selected;
            pin.selection.gameObject.SetActive(active);
            if (dispatch != null)
            {
                pin.face.color = active ? new Color32(53, 42, 37, 255) : Midnight;
                pin.face.transform.parent.GetComponent<SurfaceMapPlate>().color = active ? Signal : Mint;
                pin.symbol.color = pin.difficulty.color = SurfaceRouteCard.SignalFor(node.Difficulty);
                pin.duration.color = active ? Signal : PrimaryText;
            }
            else
            {
                pin.face.color = active ? Signal : Surface;
                pin.symbol.color = pin.duration.color = pin.difficulty.color = active ? Panel : PrimaryText;
            }
            pin.duration.text = SurfaceRouteCard.Duration(node);
            pin.difficulty.text = SurfaceRouteCard.Difficulty(node).ToUpperInvariant();
        }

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

    private Sprite FindArt(SurfaceLocationFamily family) => Array.Find(siteIcons, entry => entry.Family == family)?.Sprite;

    private RectTransform Artwork(string name, Vector2 point, Sprite sprite, float size, Color tint)
    {
        var rect = CreateRect(name, landmarks, point, new Vector2(size, size));
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.enabled = sprite != null;
        image.color = tint;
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

    private static void AddBezel(SurfaceMapPlate plate, Sprite bezel)
    {
        if (bezel == null) return;
        var image = CreateRect("Bezel", plate.rectTransform, Vector2.zero, plate.rectTransform.sizeDelta + Vector2.one * 16f)
            .gameObject.AddComponent<Image>();
        image.sprite = bezel;
        image.type = Image.Type.Sliced;
        image.raycastTarget = false;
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
