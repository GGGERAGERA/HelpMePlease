using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        [SerializeField] private Font workshopHeading;
        private const float UiWidth = 1600, UiHeight = 900, FullGridStep = 62, FootprintInset = 5;
        // Keep the active grid near the full height of its bay at all three expansion stages.
        private float CellSize => Build.AvailableRadius switch { 2 => 104, 3 => 76, _ => FullGridStep };
        private static readonly Vector2 BoardCenter = new(800, 441);
        private static readonly Rect PreviewBounds = Inset(AreaRect(TelekineticBuild.Radius, FullGridStep), -10);
        private static readonly Rect WeaponPanel = new(78, 120, 270, 612);
        private static readonly Rect ModulePanel = new(1202, 120, 320, 612);
        private static readonly Color Cyan = new(.35f, .88f, 1);
        private static readonly Color Good = new(.31f, 1, .71f);
        private static readonly Color Bad = new(1, .34f, .32f);
        private static readonly Color Amber = new Color32(255, 196, 79, 255);
        private static readonly Color Paper = new Color32(244, 243, 231, 255);
        private static readonly Color Ink = new Color32(34, 31, 25, 255);
        private static readonly Color Steel = new Color32(89, 107, 111, 255);
        private static readonly Color Brass = new Color32(72, 56, 34, 255);
        private static readonly Color AreaBorder = new Color32(126, 158, 158, 255);
        private static readonly Color OpenTile = new Color32(17, 28, 33, 255);
        private static readonly Color OpenGrid = new Color32(53, 71, 79, 255);
        private static readonly Color FogTile = new Color32(11, 21, 26, 255);
        private static readonly Color FogGrid = new Color32(26, 41, 46, 255);
        private const float AreaRevealSeconds = .32f;

        private readonly Dictionary<Vector2Int, TelekineticItem> occupiedCells = new();
        private readonly HashSet<Vector2Int> frontier = new();
        private readonly List<TelekineticItem> inspectedLinks = new(8);
        private readonly Dictionary<Vector2Int, float> revealedAt = new();
        private GUIStyle smallStyle, nameStyle, actionStyle, tooltipStyle, levelStyle, stampStyle, buttonStyle, previewStyle;
        private Vector2 weaponScroll, moduleScroll, pickupPoint, heldPointer;
        private Vector2Int heldOffset;
        private int heldTurns, heldAim;
        private TelekineticBuild preview;
        private Vector2Int previewAnchor;
        private bool previewValid;
        private string previewTitle, previewEffects;
        private bool moving, canStowHeld;
        private TelekineticItem hovered, flashed;
        private float flashAt, rejectedAt = -10;
        private int drawnAreaRadius, previousAreaRadius;
        private float areaRevealedAt;
        private string rejection;
        private static float UiScale => Mathf.Min(Screen.width / UiWidth, Screen.height / UiHeight);
        internal static Vector2 ScreenPoint(Vector2 point) =>
            new Vector2(Screen.width, Screen.height) * .5f +
            new Vector2(point.x - UiWidth * .5f, UiHeight * .5f - point.y) * UiScale;

        public static Color PartColor(TelekineticPart kind) => kind switch
        {
            TelekineticPart.Frame=>new(.33f,.46f,.52f), TelekineticPart.DMG=>new(1,.38f,.3f), TelekineticPart.FR=>new(1,.74f,.18f),
            TelekineticPart.Double=>new(.35f,.64f,1), TelekineticPart.RIC=>new(.2f,.92f,.78f), TelekineticPart.Energy=>new(.74f,.5f,1),
            TelekineticPart.Pierce=>new(1,.65f,.3f),TelekineticPart.Splash=>new(1,.43f,.15f),TelekineticPart.Chain=>new(.64f,.55f,1),
            TelekineticPart.Crit=>new(1,.35f,.7f),TelekineticPart.Slow=>new(.5f,.85f,1),TelekineticPart.Shred=>new(.68f,.9f,.4f),
            TelekineticPart.Knock=>new(1,.8f,.45f),TelekineticPart.Echo=>new(.60f,.76f,1),
            TelekineticPart.Link=>new(1,.78f,.24f),_=>new(.4f,.9f,1)
        };

        private static string Text(string key) => LocalizationService.Instance.Get(key);

        private void EnsureStyles()
        {
            if (smallStyle != null) return;
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            smallStyle.normal.textColor = new Color(.74f, .81f, .82f);
            nameStyle = new GUIStyle(smallStyle) { fontSize = 20, alignment = TextAnchor.MiddleLeft };
            nameStyle.normal.textColor = Paper;
            actionStyle = new GUIStyle(nameStyle) { alignment = TextAnchor.MiddleCenter };
            previewStyle = new GUIStyle(actionStyle) { wordWrap = true, fontSize = 18, padding = new RectOffset() };
            buttonStyle = new GUIStyle(actionStyle) { fontStyle = FontStyle.Bold, fontSize = 18 };
            stampStyle = new GUIStyle(actionStyle) { font = workshopHeading, padding = new RectOffset() };
            levelStyle = new GUIStyle(actionStyle) { fontSize = 14, fontStyle = FontStyle.Bold, padding = new RectOffset() };
            levelStyle.normal.textColor = Good;
            tooltipStyle = new GUIStyle(nameStyle) { wordWrap = true, fontSize = 16, alignment = TextAnchor.UpperLeft };
        }

        private void OnGUI()
        {
            if (!ready || station.IsRunEnded || station.Owner.IsDead || SceneTransitionOverlay.IsTransitioning) return;
            EnsureStyles();
            var matrix = GUI.matrix;
            float scale = UiScale;
            Vector2 origin = new((Screen.width - UiWidth * scale) * .5f, (Screen.height - UiHeight * scale) * .5f);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1));
            if (Editing && CanEdit) DrawConstructor();
            else if (!Editing && Time.timeScale > 0) DrawCombatHud();
            GUI.matrix = matrix;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) held = null;
        }

        private void ResetBoardFeedback()
        {
            revealedAt.Clear();
            flashed = null;
            rejectedAt = -10;
        }

        private void DrawConstructor()
        {
            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            hovered = null;
            if (held != null && e.type == EventType.MouseDrag)
            {
                heldPointer = mouse;
                moving |= (mouse - pickupPoint).sqrMagnitude >= 16;
            }

            bool onBoard = PointerCell(mouse, out var cell);
            if (onBoard) hovered = Build.At(cell);
            else if (panelView != null)
            {
                var stock = panelView.StockAt(mouse);
                if (stock != null)
                {
                    if (held == null) hovered = stock.At(mouse);
                    if (e.type == EventType.ScrollWheel)
                    {
                        stock.Scroll(e.delta.y);
                        e.Use();
                    }
                }
            }
            HandleConstructorInput(e, cell, onBoard);
            if (!Editing) return;

            if (held != null && moving && e.type == EventType.Repaint)
            {
                PointerCell(heldPointer, out var target);
                UpdatePreview(target - heldOffset);
            }
            bool showingPreview = held != null && moving && previewValid && e.type == EventType.Repaint;
            var layout = showingPreview ? preview : Build;
            var focus = showingPreview ? preview.At(previewAnchor) : held ?? hovered ?? selected;
            if (e.type == EventType.Repaint)
            {
                RefreshBoard(layout);
                if (focus == null && !merging) focus = layout.Items.FirstOrDefault(item => item.IsWeapon);
                var inspected = focus;
                if (!layout.IsInstalled(focus)) focus = null;
                inspectedLinks.Clear();
                if (focus != null)
                    foreach (var item in layout.Items)
                        if (TelekineticBuild.Adjacent(item, focus) && ActiveConnection(item, focus))
                            inspectedLinks.Add(item);
                DrawBoard(layout, focus);
                if (panelView != null)
                {
                    panelView.Inspect(layout, inspected, inspectedLinks);
                    PresentPanel(mouse);
                }
            }

            if (panelView == null)
            {
                var weapons = DrawStock(WeaponPanel, true, ref weaponScroll);
                var modules = DrawStock(ModulePanel, false, ref moduleScroll);
                if (e.type == EventType.Repaint && focus != null)
                    DrawInspection(layout, focus, focus.IsWeapon ? weapons : modules, focus.IsWeapon ? modules : weapons);
                DrawActions();
                if (TutorialController.Active?.Step == TutorialStep.OrbitalPlacement)
                    GUI.Label(new Rect(351, 111, 847, 42), Text("tutorial.rigPlacement"), actionStyle);
            }

            if (held != null && moving)
            {
                PointerCell(heldPointer, out var heldCell);
                DrawHeld(heldPointer, heldCell);
            }
            else if (panelView == null && held == null && hovered != null) DrawTooltip(mouse, hovered);
        }

        private void PresentPanel(Vector2 mouse)
        {
            bool dragging = held != null && moving;
            var target = dragging && !heldFromReserve ? panelView.Stock(held.IsWeapon) : null;
            panelView.PresentStock(hovered, held, merging ? selected : null, target, canStowHeld, mouse);
            panelView.Actions(AutoRotate, held == null ? selected : null, merging);
            if (dragging && previewValid)
                panelView.Notice(previewTitle, previewEffects == Text("constructor.same") ? null : previewEffects);
            else if (dragging && PreviewBounds.Contains(heldPointer))
                panelView.Notice(preview.Message, error: true);
            else if (Time.unscaledTime - rejectedAt < 2.4f)
                panelView.Notice(rejection, error: true);
            else if (merging)
                panelView.Notice(Text("constructor.pairHint"));
            else if (TutorialController.Active?.Step == TutorialStep.OrbitalPlacement)
                panelView.Notice(Text("tutorial.rigPlacement"));
            else
                panelView.Notice(null);
        }

        private void RefreshBoard(TelekineticBuild layout)
        {
            occupiedCells.Clear();
            frontier.Clear();
            occupiedCells.Add(Vector2Int.zero, null);
            foreach (var item in layout.Items)
                for (int i = 0; i < item.CellCount; i++)
                    occupiedCells.Add(item.Cell(i), item);

            foreach (var p in occupiedCells.Keys)
                foreach (var side in TelekineticBuild.Sides)
                {
                    var adjacent = p + side;
                    if (InsideUnlocked(adjacent) && !occupiedCells.ContainsKey(adjacent)) frontier.Add(adjacent);
                }

            if (panelView != null) return;
            foreach (var p in frontier)
                if (!revealedAt.ContainsKey(p)) revealedAt[p] = Time.unscaledTime;
        }

        private static int CellRing(Vector2Int cell) => Mathf.Max(Mathf.Abs(cell.x), Mathf.Abs(cell.y));
        private bool InsideUnlocked(Vector2Int cell) => CellRing(cell) <= Build.AvailableRadius;

        private static Rect AreaRect(int radius, float step)
        {
            float size = (radius * 2 + 1) * step;
            return new Rect(BoardCenter - Vector2.one * (size * .5f), Vector2.one * size);
        }

        private static Rect ClipToBoard(Rect tile) => Rect.MinMaxRect(
            Mathf.Max(PreviewBounds.xMin, tile.xMin), Mathf.Max(PreviewBounds.yMin, tile.yMin),
            Mathf.Min(PreviewBounds.xMax, tile.xMax), Mathf.Min(PreviewBounds.yMax, tile.yMax));

        private void Stamp(Rect rect, string text, int size, Color tint)
        {
            stampStyle.fontSize = size;
            stampStyle.normal.textColor = tint;
            GUI.Label(rect, text, stampStyle);
        }

        private static void Stripes(float x, float y, int count, Color tint)
        {
            for (int i = 0; i < count; i++, x += 17)
                Link(new Vector2(x, y + 20), new Vector2(x + 13, y), tint, 9);
        }

        private static void Tag(Rect rect, Color tint)
        {
            Fill(new Rect(rect.x + 7, rect.y, rect.width - 14, rect.height), tint);
            Fill(new Rect(rect.x, rect.y + 7, rect.width, rect.height - 14), tint);
        }

        private void DrawArea(float now)
        {
            int active = Build.AvailableRadius;
            var badge = new Rect(78, 35, 96, 60);
            Tag(badge, Amber);
            Stamp(badge, "42", 32, Ink);
            Stripes(1066, 55, 6, Steel);
            int side = active * 2 + 1;
            Stamp(new Rect(1198, 41, 148, 50), $"{side}x{side}", 26, Amber);
            Stripes(96, 832, 6, Steel);
            Stripes(1412, 832, 6, Steel);
            if (active != drawnAreaRadius)
            {
                previousAreaRadius = active > drawnAreaRadius ? drawnAreaRadius : active;
                drawnAreaRadius = active;
                areaRevealedAt = now;
            }

            float reveal = Mathf.Clamp01((now - areaRevealedAt) / AreaRevealSeconds);
            int fog = Mathf.Min(active + 1, TelekineticBuild.Radius);
            for (int i = -active; i <= active; i++)
            {
                float y = BoardCenter.y + i * CellSize;
                float tick = i == 0 ? 23 : 12;
                Fill(new Rect(371, y - 1, tick, 3), Steel);
                Fill(new Rect(1179 - tick, y - 1, tick, 3), Steel);
            }
            for (int y = -fog; y <= fog; y++)
            for (int x = -fog; x <= fog; x++)
            {
                var cell = new Vector2Int(x, y);
                int ring = CellRing(cell);
                Rect rect = Inset(CellRect(cell), 1);
                if (ring <= active)
                {
                    float light = ring <= previousAreaRadius ? 1 : reveal;
                    Fill(rect, Color.Lerp(FogTile, OpenTile, light));
                    Border(rect, Color.Lerp(FogGrid, OpenGrid, light), 2);
                    Fill(new Rect(rect.center - Vector2.one * 2, Vector2.one * 4), OpenGrid);
                }
                else
                {
                    rect = ClipToBoard(rect);
                    Fill(rect, Color.Lerp(Color.clear, FogTile, reveal));
                    Border(rect, Color.Lerp(Color.clear, FogGrid, reveal), 1);
                }
            }

            // Always mark the actual placement limit, even during the reveal.
            Border(AreaRect(active, CellSize), AreaBorder, 2);
        }

        private void DrawGrid(float now)
        {
            DrawArea(now);
            foreach (var p in frontier)
            {
                float reveal = 1 - Mathf.Clamp01((now - revealedAt[p]) * 4f);
                Rect rect = Inset(CellRect(p), 2);
                Fill(rect, Color.Lerp(new Color(.09f, .19f, .22f), new Color(.09f, .31f, .35f), reveal));
                Border(rect, Color.Lerp(new Color(.17f, .36f, .39f), Cyan, reveal), 2);
                Fill(new Rect(rect.center - new Vector2(8, 2), new Vector2(16, 4)), AreaBorder);
                Fill(new Rect(rect.center - new Vector2(2, 8), new Vector2(4, 16)), AreaBorder);
            }
            // A cell can leave and re-enter the frontier after moving or stowing a part.
            foreach (var p in occupiedCells.Keys) revealedAt.Remove(p);

            Rect core = Inset(CellRect(Vector2Int.zero), FootprintInset);
            Fill(core, new Color(.15f, .22f, .23f));
            Border(core, Color.Lerp(AreaBorder, Paper, .7f + .3f * Mathf.Sin(now * 3)), 2);
            if (Character != null && Character.GameplayIcon != null)
                DrawSprite(core, Character.GameplayIcon, Color.white);
            else Stamp(core, "42", 18, Paper); // Construction lab can run without a character.
        }

        private void DrawBoard(TelekineticBuild layout, TelekineticItem focus)
        {
            float now = Time.unscaledTime;
            if (panelView != null) panelView.ShowGrid(Build.AvailableRadius, CellSize, frontier);
            else DrawGrid(now);

            foreach (var item in layout.Items)
            {
                bool projected = layout == preview && item.Id == held.Id;
                bool lifted = held == item && moving;
                float flash = item == flashed ? 1 - Mathf.Clamp01((now - flashAt) * 3) : 0;
                bool candidate = merging && TelekineticBuild.IsMergePair(selected, item);
                bool inspecting = item == focus || inspectedLinks.Contains(item);
                Color outline = projected || candidate ? Good : inspecting ? Amber : item == selected ? Cyan : FrameTint(item.Kind);
                Color fill = Color.Lerp(inspecting ? Brass : PlateTint(item.Kind), Good, flash * .52f);
                outline = Color.Lerp(outline, Good, flash);
                if (merging && item == selected) outline = Cyan;
                if (projected) fill = Color.Lerp(fill, Good, .22f);
                if (now - rejectedAt < 2.4f && HasDisconnectedCell(item, Build) ||
                    held != null && !previewValid && preview != null && HasDisconnectedCell(item, preview)) outline = Bad;
                if (lifted) { outline.a *= .32f; fill.a *= .45f; }
                DrawFootprint(item, fill, outline, projected || candidate || inspecting || item == selected ? 3 : 2);

                if (lifted) continue;
                Vector2 point = ToUi(item.Kind == TelekineticPart.RIC ? item.Position : item.Center);
                float size = CellSize * (item.Kind == TelekineticPart.Saw ? 2.12f : item.IsWeapon ? .9f : .8f);
                DrawOrientedIcon(point, size, item);
                if (item.IsModule)
                    foreach (var pair in pairs)
                    {
                        var mark = point + new Vector2(1, -1) * ((CellSize - FullGridStep) * .5f);
                        if (pair.Boost?.Id == item.Id) DrawGlitchMark(mark, true);
                        if (pair.Block?.Id == item.Id) DrawGlitchMark(mark, false);
                    }
                if (item.IsModule && (Suppressed || !HasRecipient(item)))
                {
                    Vector2 corner = CellRect(item.Position).max - new Vector2(14, 14);
                    Link(corner - new Vector2(4, 4), corner + new Vector2(4, 4), Bad, 2);
                    Link(corner - new Vector2(4, -4), corner + new Vector2(4, -4), Bad, 2);
                }
                if (item.Level > 1)
                {
                    var badge = new Rect(CellRect(item.Position).min + Vector2.one * 2, new Vector2(21, 18));
                    Fill(badge, OpenTile);
                    Border(badge, AreaBorder, 1);
                    GUI.Label(badge, TelekineticBuild.Roman(item.Level), levelStyle);
                }
            }

            foreach (var pair in occupiedCells)
            {
                DrawConnection(pair.Key, pair.Value, Vector2Int.right, focus);
                DrawConnection(pair.Key, pair.Value, Vector2Int.up, focus);
            }
        }

        private bool HasRecipient(TelekineticItem module)
        {
            TelekineticItem first = null;
            for (int i = 0; i < module.CellCount; i++)
                foreach (var side in TelekineticBuild.Sides)
                {
                    if (!occupiedCells.TryGetValue(module.Cell(i) + side, out var item) ||
                        item == null || item == first || !FeedsWeapon(module, item)) continue;
                    if (module.Kind != TelekineticPart.Link || first != null) return true;
                    first = item;
                }
            return false;
        }

        private static bool HasDisconnectedCell(TelekineticItem item, TelekineticBuild layout)
        {
            for (int i = 0; i < item.CellCount; i++)
                if (layout.Disconnected.Contains(item.Cell(i))) return true;
            return false;
        }

        private bool ActiveConnection(TelekineticItem item, TelekineticItem next) =>
            !Suppressed && item != null && next != null &&
                ModuleFactor(item) != 0 && ModuleFactor(next) != 0 &&
                (FeedsWeapon(item, next) && HasRecipient(item) || FeedsWeapon(next, item) && HasRecipient(next) ||
                 item.Kind == TelekineticPart.Energy && EnergyAffects(next) ||
                 next.Kind == TelekineticPart.Energy && EnergyAffects(item));

        private void DrawConnection(Vector2Int p, TelekineticItem item, Vector2Int side, TelekineticItem focusItem)
        {
            if (!occupiedCells.TryGetValue(p + side, out var next) || item == next) return;
            if (moving && (held == item && item != null || held == next && next != null)) return;
            bool active = ActiveConnection(item, next);
            bool focus = focusItem != null && (item?.Id == focusItem.Id || next?.Id == focusItem.Id);
            Vector2 axis = new(side.x, -side.y);
            Vector2 center = ToUi(p) + axis * (CellSize * .5f);
            bool lit = focus && active;
            Color color = lit ? Amber : active ? new Color(.18f, .63f, .65f) : Steel;
            Vector2 end = axis * (lit ? CellSize * .15f : FootprintInset);
            Link(center - end, center + end, color, lit ? Mathf.Round(CellSize * .09f) : 3);
        }

        private Rect DrawStock(Rect panel, bool weapons, ref Vector2 scroll)
        {
            Fill(new Rect(panel.x, panel.y, panel.width, 4), Steel);
            Fill(new Rect(panel.x, panel.yMax - 6, panel.width, 6), OpenTile);
            Stripes(panel.xMax - 68, panel.y + 16, 3, Steel);
            if (held != null && moving && !heldFromReserve && held.IsWeapon == weapons)
            {
                bool overPanel = panel.Contains(heldPointer);
                Color tint = canStowHeld ? Good : Bad;
                if (overPanel || canStowHeld)
                {
                    tint.a = overPanel ? .13f : .04f;
                    Fill(panel, tint);
                    tint.a = overPanel ? 1f : .35f;
                    Border(panel, tint, overPanel ? 2 : 1);
                }
            }

            Rect viewport = Rect.MinMaxRect(panel.xMin + 10, panel.yMin + 51, panel.xMax - 10, panel.yMax - 13);
            const float stride = 56;
            int count = 0;
            foreach (var item in Build.Reserve)
                if (item.IsWeapon == weapons) count++;

            var e = Event.current;
            bool inside = viewport.Contains(e.mousePosition);
            float rowWidth = viewport.width - 18;
            scroll = GUI.BeginScrollView(viewport, scroll,
                new Rect(0, 0, rowWidth, Mathf.Max(viewport.height - 1, count * stride)));

            int index = 0;
            TelekineticItem mergeTarget = null;
            foreach (var item in Build.Reserve)
            {
                if (item.IsWeapon != weapons) continue;
                Rect row = new(0, index++ * stride, rowWidth, 49);
                // Keep the scroll position and list order stable while the item is in hand.
                if (held == item) continue;
                bool over = inside && held == null && row.Contains(e.mousePosition);
                Fill(row, over ? Brass : OpenTile);
                bool candidate = merging && TelekineticBuild.IsMergePair(selected, item);
                Border(row, candidate ? Good : over ? Amber : Steel, 2);
                DrawIcon(new Rect(row.x + 5, row.y + 4, 51, 41), item.Kind);
                GUI.Label(new Rect(row.x + 62, row.y, row.width - 66, row.height),
                    ItemName(item), nameStyle);
                if (!over) continue;
                hovered = item;
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    if (merging) mergeTarget = item;
                    else BeginHold(item, item.Position, true, e.mousePosition + viewport.position - scroll);
                    e.Use();
                }
            }

            if (count == 0)
                GUI.Label(new Rect(0, 0, rowWidth, 50), Text("constructor.emptyStock"), smallStyle);
            GUI.EndScrollView();
            if (mergeTarget != null) FinishMerge(mergeTarget);
            float top = Mathf.Max(panel.y + 142, viewport.y + count * stride + 15);
            return Rect.MinMaxRect(panel.x + 14, top, panel.xMax - 14, panel.yMax - 20);
        }

        private static (string label, string delta) ConnectionBonus(WeaponModifiers modifiers, CapturedAttack attack)
        {
            bool damage = modifiers.DamageBonus > 0 && modifiers.RateBonus == 0;
            float bonus = damage ? modifiers.DamageBonus : modifiers.RateBonus;
            if (bonus <= 0) return default;
            float value = damage ? attack.Damage : attack.AttacksPerSecond;
            string label = string.Format(Text(damage ? "reward.rig.card.DMG" : "reward.rig.card.FR"), bonus * 100);
            return (label, $"{value / (1 + bonus):0.##} → {value:0.##}");
        }

        // Use only the space below the reserve rows. A full stock keeps its entire scroll area.
        private void DrawInspection(TelekineticBuild layout, TelekineticItem focus, Rect primary, Rect secondary)
        {
            const float minHeight = 265;
            if (primary.height < minHeight && secondary.height < minHeight) return;
            var modifiers = focus.IsWeapon ? ActiveModifiers(focus, layout) : default;
            var attack = focus.IsWeapon ? DescribeAttack(focus, modifiers) : null;
            if (primary.height >= minHeight)
            {
                float x = primary.x, w = primary.width;
                Rect tray = new(x, primary.y, w, 594 - primary.y);
                Fill(tray, OpenTile);
                Border(tray, Steel, 2);
                for (int i = -2; i <= 2; i++)
                {
                    float tick = i == 0 ? 13 : 7;
                    float y = tray.center.y - 14 + i * 16;
                    Fill(new Rect(tray.x + 5, y, tick, 2), Steel);
                    Fill(new Rect(tray.xMax - 5 - tick, y, tick, 2), Steel);
                }
                float size = Mathf.Min(216, tray.height - 68);
                var art = new Rect(tray.center - new Vector2(size / 2, size / 2 + 14), Vector2.one * size);
                DrawIcon(art, focus.Kind);
                Stamp(new Rect(x, 546, w - 42, 38), TelekineticBuild.Label(focus.Kind) + " " +
                    TelekineticBuild.Roman(focus.Level), 16, Cyan);
                for (int i = 0; i < focus.CellCount; i++)
                {
                    var cell = focus.Footprint[i];
                    Fill(new Rect(tray.xMax - 38 + 13 * cell.x, tray.yMax - 29 - 13 * cell.y, 10, 10), Amber);
                }
                if (attack != null)
                {
                    string unit = focus.Kind == TelekineticPart.Saw ? Text("constructor.contact")
                        : attack.Profile.Pellets > 1 ? Text("constructor.pellet") : "";
                    GUI.Label(new Rect(x, 608, w, 40),
                        string.Format(Text("constructor.damage"), attack.Damage, unit), actionStyle);
                    if (focus.Kind == TelekineticPart.Saw)
                        GUI.Label(new Rect(x, 653, w, 45),
                            string.Format(Text("constructor.radius"), attack.Profile.ContactRadius), actionStyle);
                    else
                    {
                        GUI.Label(new Rect(x, 653, w - 60, 45), $"{Mathf.Repeat(focus.Heading, 360):0.#}°", actionStyle);
                        DrawOrientedIcon(new Vector2(x + w - 52, 675), 64, focus);
                    }
                }
                else GUI.Label(new Rect(x, 618, w, 68),
                    $"{Text("constructor.weapons")}  ×  {inspectedLinks.Count}", actionStyle);
            }
            if (secondary.height < minHeight) return;
            float left = secondary.x, width = secondary.width;
            int count = inspectedLinks.Count;
            bool same = count > 0;
            for (int i = 1; i < count; i++)
                same &= inspectedLinks[i].Kind == inspectedLinks[0].Kind;
            string label = same ? TelekineticBuild.Label(inspectedLinks[0].Kind)
                : Text(focus.IsWeapon ? "constructor.modules" : "constructor.weapons").ToUpperInvariant();
            var tag = new Rect(left, secondary.y, width, 54);
            Tag(tag, count > 0 ? Amber : Steel);
            Stamp(tag, label + " x " + count, 18, count > 0 ? Ink : Paper);
            if (count > 0)
            {
                float step = Mathf.Min(64, width / count);
                for (int i = 0; i < count; i++)
                    DrawIcon(new Rect(tag.center.x + (i - count * .5f) * step + 3, tag.yMax + 14,
                        step - 6, 48), inspectedLinks[i].Kind);
            }
            if (attack == null) return;
            float stats = tag.yMax + 78;
            Fill(new Rect(left, stats, width, 2), Steel);
            var bonus = ConnectionBonus(modifiers, attack);
            if (bonus.label != null)
            {
                GUI.Label(new Rect(left, stats + 2, width, 40), bonus.label, actionStyle);
                buttonStyle.normal.textColor = Amber;
                GUI.Label(new Rect(left, stats + 42, width, 38), bonus.delta, buttonStyle);
            }
            else
                GUI.Label(new Rect(left, stats + 2, width, 72), focus.Kind == TelekineticPart.Saw
                    ? string.Format(Text("constructor.interval"), 1f / attack.AttacksPerSecond)
                    : string.Format(Text("constructor.range"), attack.Profile.Range), actionStyle);
            GUI.Label(new Rect(left, 656, width, 48),
                string.Format(Text("constructor.rate"), attack.AttacksPerSecond), actionStyle);
        }

        private void HandleConstructorInput(Event e, Vector2Int cell, bool onBoard)
        {
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && hovered != null:
                    if (merging) FinishMerge(hovered);
                    else BeginHold(hovered, onBoard ? cell : hovered.Position, !onBoard, e.mousePosition);
                    e.Use();
                    break;

                case EventType.MouseUp when e.button == 0 && held != null:
                    FinishHold(e.mousePosition, cell, onBoard);
                    e.Use();
                    break;

                case EventType.ScrollWheel when onBoard && held?.IsWeapon == true:
                    heldAim = (heldAim + (e.delta.y > 0 ? 7 : 1)) % 8;
                    moving = true;
                    preview = null;
                    e.Use();
                    break;

                case EventType.ScrollWheel when onBoard && held == null && selected?.IsWeapon == true:
                    if (TurnWeapon(selected, e.delta.y > 0 ? -1 : 1)) Flash(selected);
                    e.Use();
                    break;

                case EventType.KeyDown:
                    switch (e.keyCode)
                    {
                        case KeyCode.R:
                            if (held != null)
                            {
                                preview = null;
                                heldTurns = (heldTurns + 1) % 4;
                                heldOffset = TelekineticItem.RotateOffset(heldOffset, 1);
                                moving = true;
                            }
                            else if (selected != null) Feedback(selected, Rotate(selected));
                            break;
                        case KeyCode.Delete: StowSelected(); break;
                        case KeyCode.M when held == null: ToggleMerge(); break;
                        case KeyCode.F: AutoRotate = !AutoRotate; break;
                        default: return;
                    }
                    e.Use();
                    break;
            }
        }

        private void BeginHold(TelekineticItem item, Vector2Int cell, bool fromReserve, Vector2 mouse)
        {
            held = item;
            selected = fromReserve ? null : item;
            heldFromReserve = fromReserve;
            canStowHeld = !fromReserve && Build.CanRemove(item);
            heldOffset = cell - item.Position;
            heldTurns = item.QuarterTurns;
            heldAim = item.AimSteps;
            preview = null;
            previewValid = false;
            pickupPoint = heldPointer = mouse;
            rejectedAt = -10;
            moving = fromReserve;
            merging = false;
            Build.Disconnected.Clear();
        }

        private void FinishHold(Vector2 mouse, Vector2Int cell, bool onBoard)
        {
            var item = held;
            held = null;
            preview = null;
            if (!moving && (mouse - pickupPoint).sqrMagnitude < 16) return;
            if (onBoard)
            {
                Vector2Int anchor = cell - heldOffset;
                if (!heldFromReserve && item.Position == anchor && item.QuarterTurns == heldTurns)
                {
                    if (item.AimSteps != heldAim && TurnWeapon(item, heldAim - item.AimSteps)) Flash(item);
                    return;
                }
                bool placed = Apply(Build.Drop(item, anchor, heldTurns, heldAim));
                Feedback(item, placed);
                if (placed) selected = item;
            }
            else if (panelView != null ? panelView.Stock(item.IsWeapon).Contains(mouse)
                : (item.IsWeapon ? WeaponPanel : ModulePanel).Contains(mouse))
            {
                if (!heldFromReserve) StowSelected();
            }
            else
            {
                rejectedAt = Time.unscaledTime;
                rejection = PreviewBounds.Contains(mouse) ? TelekineticBuild.OutsideField :
                    Text("constructor.dropHint");
            }
        }

        private void UpdatePreview(Vector2Int anchor)
        {
            if (preview != null && previewAnchor == anchor) return;
            previewAnchor = anchor;
            previewValid = Build.PreviewDrop(held, anchor, heldTurns, heldAim, out preview);
            if (!previewValid) return;

            var projected = preview.At(anchor);
            TelekineticItem exchanged = null;
            for (int i = 0; i < projected.CellCount; i++)
                if (Build.At(projected.Cell(i)) is { } current && current != held) { exchanged = current; break; }
            previewTitle = ItemName(projected, true);
            if (exchanged != null)
                previewTitle += "   ·   " + string.Format(Text(heldFromReserve ? "constructor.swapStock" : "constructor.swapGrid"), ItemName(exchanged, true));
            if (projected.IsWeapon && projected.Kind != TelekineticPart.Saw)
                previewTitle += $"   ·   {Mathf.Repeat(projected.Heading, 360):0.#}°";
            if (projected.IsModule)
            {
                int count = CountWeapons(projected, preview);
                previewTitle += Suppressed ? "   ·   Подавлен" :
                    projected.Kind == TelekineticPart.Link && count < 2 ? $"   ·   Неактивен, нужно два ствола ({count}/2)" :
                    $"   ·   Связано стволов: {count}";
            }
            if (!preview.Items.Any(weapon => weapon.IsWeapon))
            {
                previewEffects = Text("constructor.none");
                return;
            }

            // Use the very same capped attack profiles as combat, including any lost connections.
            var changes = new List<string>();
            foreach (var weapon in preview.Items)
            {
                if (!weapon.IsWeapon) continue;
                var original = Build.Items.FirstOrDefault(w => w.Id == weapon.Id) ?? held;
                var before = CaptureAttack(original);
                var after = DescribeAttack(weapon, ActiveModifiers(weapon, preview));
                string delta = AttackChanges(before, after);
                if (delta.Length == 0 && weapon == projected)
                    delta = string.Format(Text("constructor.preview"), after.Damage, after.AttacksPerSecond);
                if (delta.Length > 0) changes.Add(ItemName(weapon) + "   " + delta);
            }
            if (changes.Count == 0)
                previewEffects = heldFromReserve && exchanged?.IsWeapon == true
                    ? string.Format(Text("constructor.count"), Build.Items.Count(w => w.IsWeapon), preview.Items.Count(w => w.IsWeapon))
                    : Text("constructor.same");
            else
            {
                var lines = changes.GroupBy(change => change).Select(group =>
                    group.Count() > 1 ? $"{group.Count()} × {group.Key}" : group.Key);
                previewEffects = string.Join("     |     ", lines);
                if (actionStyle.CalcSize(new GUIContent(previewEffects)).x > 1000)
                    previewEffects = changes[0] + (changes.Count > 1 ? $"   ·   Ещё стволов: {changes.Count - 1}" : "");
            }
        }

        private static string AttackChanges(CapturedAttack before, CapturedAttack after)
        {
            var changes = new List<string>();
            void Compare(string name, float a, float b)
            {
                if (!Mathf.Approximately(a, b)) changes.Add($"{name} {a:0.##} → {b:0.##}");
            }
            Compare(after.Profile.Pellets > 1 ? "Урон за дробину" : "Урон", before.Damage, after.Damage);
            Compare("Атак/с", before.AttacksPerSecond, after.AttacksPerSecond);
            Compare("Залпы", before.Volleys, after.Volleys);
            Compare("Рикошеты", before.Ricochets, after.Ricochets);
            Compare("Пробитие", before.Profile.BodyPierces, after.Profile.BodyPierces);
            Compare("По области", before.Impact.SplashDamage, after.Impact.SplashDamage);
            Compare("Цепь", before.Impact.ChainDamage, after.Impact.ChainDamage);
            Compare("Замедление, %", 100 * (1 - before.Impact.Slow), 100 * (1 - after.Impact.Slow));
            Compare("Толчок", before.Profile.Knockback, after.Profile.Knockback);
            Compare("Повторы", before.Echoes, after.Echoes);
            Compare("Урон Эхо", before.Damage * (before.EchoFractions?.Sum() ?? 0),
                after.Damage * (after.EchoFractions?.Sum() ?? 0));
            Compare("Бонус LINK", LinkBonus(before), LinkBonus(after));
            if (before.Profile.BypassShields != after.Profile.BypassShields)
                changes.Add(after.Profile.BypassShields ? "Обход щита включён" : "Обход щита выключен");
            return string.Join("   ·   ", changes);
        }

        private void DrawHeld(Vector2 mouse, Vector2Int cell)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (previewValid)
            {
                var item = preview.At(previewAnchor);
                if (item.IsWeapon && item.Kind != TelekineticPart.Saw)
                {
                    float angle = item.Heading * Mathf.Deg2Rad;
                    Vector2 axis = new(Mathf.Cos(angle), -Mathf.Sin(angle));
                    Vector2 point = ToUi(item.Center);
                    // At the outer rows keep the aim indicator clear of the tutorial and action bar.
                    float length = CellSize * 1.15f;
                    if (axis.y < 0) length = Mathf.Min(length, (point.y - PreviewBounds.yMin - 3) / -axis.y);
                    if (axis.y > 0) length = Mathf.Min(length, (PreviewBounds.yMax - point.y - 3) / axis.y);
                    Vector2 tip = point + axis * length;
                    Vector2 wing = Vector2.Perpendicular(axis) * 7;
                    Link(point + axis * (CellSize * .37f), tip, Good, 3);
                    Link(tip, tip - axis * 11 + wing, Good, 3);
                    Link(tip, tip - axis * 11 - wing, Good, 3);
                }
                if (panelView != null) return;
                GUI.Label(new Rect(320, 738, 1020, 28), previewTitle, smallStyle);
                GUI.Label(new Rect(320, 766, 1020, 48), previewEffects, previewStyle);
                return;
            }

            if (PreviewBounds.Contains(mouse))
            {
                var ghost = new TelekineticItem(0, held.Kind, cell - heldOffset, heldTurns);
                DrawFootprint(ghost, new Color(Bad.r, Bad.g, Bad.b, .19f), Bad, 2);
                for (int i = 0; i < ghost.CellCount; i++)
                    if (!InsideUnlocked(ghost.Cell(i))) DrawOutsidePreviewCell(ghost.Cell(i));
                if (panelView == null) DrawReason(preview.Message);
            }

            Vector2 handCenter = new(Mathf.Min(mouse.x + 25, UiWidth - 24), Mathf.Min(mouse.y + 25, UiHeight - 24));
            Rect hand = new(handCenter - Vector2.one * 21, Vector2.one * 42);
            Fill(hand, new Color(.035f, .075f, .104f, .95f));
            Border(hand, held.IsWeapon ? Cyan : PartColor(held.Kind), 1);
            DrawIcon(Inset(hand, 4), held.Kind);
        }

        private void DrawOutsidePreviewCell(Vector2Int cell)
        {
            Rect rect = ClipToBoard(Inset(CellRect(cell), 3));
            if (rect.width < 4 || rect.height < 4) return;

            Fill(rect, new Color(Bad.r, Bad.g, Bad.b, .28f));
            Border(rect, Bad, 2);
            if (rect.width < 18 || rect.height < 18) return;
            Vector2 diagonal = new(7, 7);
            Vector2 opposite = new(7, -7);
            Link(rect.center - diagonal, rect.center + diagonal, Bad, 2);
            Link(rect.center - opposite, rect.center + opposite, Bad, 2);
        }

        private void DrawActions()
        {
            if (Action(new Rect(1380, 45, 132, 42), Text("constructor.close"), true))
            {
                station.Interaction.CloseConstructor();
                return;
            }

            if (Action(new Rect(88, 761, 218, 38), AutoRotate ? Text("constructor.autoOn") : Text("constructor.autoOff"), true))
                AutoRotate = !AutoRotate;

            if (selected != null && held == null && selected.CanMerge && selected.Level < 3 &&
                Action(new Rect(1364, 761, 148, 38), merging ? Text("constructor.pair") : Text("constructor.merge"), merging))
                ToggleMerge();

            if (Time.unscaledTime - rejectedAt < 2.4f) DrawReason(rejection);
            else if (merging)
                GUI.Label(new Rect(320, 760, 1020, 40), Text("constructor.pairHint"), actionStyle);
            else if (held == null && selected != null)
                GUI.Label(new Rect(320, 760, 1020, 40), ItemName(selected, true) +
                    "   ·   " + Text("constructor.stowHint") + (selected.CanMerge && selected.Level < 3 ? "   ·   " + Text("constructor.mergeHint") : ""), smallStyle);
        }

        private void DrawReason(string message)
        {
            Color old = GUI.contentColor;
            GUI.contentColor = new Color(1, .62f, .59f);
            GUI.Label(new Rect(320, 760, 1020, 40), message, actionStyle);
            GUI.contentColor = old;
        }

        private bool Action(Rect rect, string label, bool accent)
        {
            bool over = rect.Contains(Event.current.mousePosition) && held == null;
            Tag(rect, over ? Paper : accent ? Amber : Steel);
            buttonStyle.normal.textColor = over || accent ? Ink : Paper;
            GUI.Label(rect, label, buttonStyle);
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal void ToggleMerge()
        {
            merging = !merging && selected != null && selected.CanMerge && selected.Level < 3;
            rejectedAt = -10;
        }

        private void FinishMerge(TelekineticItem target)
        {
            bool merged = Merge(selected, target);
            Feedback(selected, merged);
            if (merged) merging = false;
        }

        internal void StowSelected()
        {
            if (selected == null || held != null) return;
            if (Remove(selected))
            {
                Feedback(selected, true);
                CancelSelection();
            }
            else Feedback(selected, false);
        }

        private void Feedback(TelekineticItem item, bool changed)
        {
            if (changed)
            {
                if (panelView == null)
                {
                    revealedAt.Clear();
                    foreach (var p in frontier) revealedAt[p] = Time.unscaledTime - 1;
                }
                Flash(item);
                AudioService.Instance?.Play(AudioCueId.UIConfirm);
            }
            else
            {
                rejectedAt = Time.unscaledTime;
                rejection = Build.Message;
            }
        }

        private void Flash(TelekineticItem item)
        {
            flashed = item;
            flashAt = Time.unscaledTime;
            rejectedAt = -10;
        }

        private void DrawTooltip(Vector2 mouse, TelekineticItem item)
        {
            string name = ItemName(item, showFirstLevel: item.IsWeapon || item.CanMerge);
            string effect = CompactEffect(item);
            float width = item.IsWeapon ? 304 : 256;
            float height = 40 + tooltipStyle.CalcHeight(new GUIContent(effect), width - 24);
            float x = mouse.x + 20;
            if (Build.IsInstalled(item))
            {
                var area = AreaRect(Build.AvailableRadius, CellSize);
                x = mouse.x < BoardCenter.x ? area.xMin - width - 14 : area.xMax + 14;
            }
            else if (mouse.x > BoardCenter.x) x = mouse.x - width - 20;
            Rect rect = new(Mathf.Clamp(x, 12, UiWidth - width - 12),
                Mathf.Clamp(mouse.y + 20, WeaponPanel.yMin, Mathf.Max(WeaponPanel.yMin, WeaponPanel.yMax - height)), width, height);
            Fill(rect, OpenTile);
            Border(rect, Amber, 2);
            Fill(new Rect(rect.x, rect.y, width, 30), Amber);
            buttonStyle.normal.textColor = Ink;
            GUI.Label(new Rect(rect.x + 12, rect.y + 1, width - 24, 28), name, buttonStyle);
            GUI.Label(new Rect(rect.x + 12, rect.y + 32, width - 24, height - 32), effect, tooltipStyle);
        }

        internal static string ItemName(TelekineticItem item, bool showFirstLevel = false)
        {
            string name = item.Kind switch
            {
                TelekineticPart.Shotgun => Text("bunker.module_name.shotgun"),
                TelekineticPart.Sniper => Text("bunker.module_name.sniper"),
                TelekineticPart.Saw => Text("bunker.module_name.saw"),
                _ => TelekineticBuild.Label(item.Kind)
            };
            return showFirstLevel || item.Level > 1 ? $"{name} {TelekineticBuild.Roman(item.Level)}" : name;
        }

        private static float LinkBonus(CapturedAttack attack) =>
            attack.Impact.Links == null ? 0 : attack.Impact.Links.Max(link => link.Fraction) * attack.Damage;

        private string CompactEffect(TelekineticItem item) => DescribeItem(item, Build, out _, true);

        internal string DescribeItem(TelekineticItem item, TelekineticBuild layout, out string bonus, bool listLinks = false)
        {
            bonus = string.Empty;
            if (item.IsWeapon)
            {
                var modifiers = ActiveModifiers(item, layout);
                var attack = DescribeAttack(item, modifiers);
                if (!listLinks)
                {
                    var change = ConnectionBonus(modifiers, attack);
                    if (change.label != null) bonus = $"{change.label}   {change.delta}";
                }
                return WeaponTooltip(item, layout, listLinks, modifiers, attack);
            }

            var modifier = new WeaponModifiers();
            ApplyModule(ref modifier, item, layout);
            string effect = item.Kind switch
            {
                TelekineticPart.DMG => $"Урон атак +{modifier.DamageBonus:P0}",
                TelekineticPart.FR => $"Частота атак +{modifier.RateBonus:P0}",
                TelekineticPart.Double => "Дополнительная атака",
                TelekineticPart.RIC => $"Рикошеты +{modifier.Ricochets}",
                TelekineticPart.Energy => $"Сила числовых эффектов соседних модулей +{Modules.EnergyBonus * item.Level:P0}",
                TelekineticPart.Pierce => $"+{Mathf.RoundToInt(Modules.PierceBodies * modifier.PierceStrength)} цели до рикошета. Только снаряды.",
                TelekineticPart.Splash => $"Первое попадание залпа наносит {modifier.SplashFraction:P0} урона соседям в радиусе {Modules.SplashRadius:0.##} м.",
                TelekineticPart.Chain => $"При прямом убийстве дуга наносит {modifier.ChainFraction:P0} урона. До {ChainMaxJumps} добиваний за залп.",
                TelekineticPart.Crit => $"Каждая атака ×{modifier.CritMultiplier:0.##} урона",
                TelekineticPart.Slow => $"Замедляет на {Mathf.Min(modifier.SlowReduction, 1 - MinSlowFactor):P0} на {Modules.SlowSeconds:0.##} с. Предел {1 - MinSlowFactor:P0}.",
                TelekineticPart.Shred => "Атака обходит щиты",
                TelekineticPart.Knock => $"Добавляет {Mathf.Clamp01(modifier.Knockback / MaxKnockback):P0} разницы между базовым толчком и пределом {MaxKnockback:0.##}.",
                TelekineticPart.Echo => $"Через {Modules.EchoDelay:0.##} с повторяет атаку из прежней точки с {modifier.EchoFractions?[0] ?? 0:P0} урона.",
                TelekineticPart.Link => $"Два разных ствола рядом. Попади обоими в одну цель за {TelekineticModuleTuning.LinkSeconds:0.#} с для бонуса {modifier.Links?[0].Fraction ?? 0:P0} от первого удара.",
                _ => "Соединяет части конструкции"
            };
            if (!layout.IsInstalled(item)) return effect;
            if (Suppressed) return "Отключён аномалией";
            if (ModuleFactor(item) == 0) return LocalizationService.Instance.Get("world.anomaly.glitch.block");
            if (!item.IsModule) return effect;
            int recipients = CountWeapons(item, layout);
            if (item.Kind == TelekineticPart.Link && recipients < 2)
                return $"Неактивен. Стволов рядом {recipients}/2.\n" + effect;
            if (!listLinks && recipients > 0) return effect;
            return recipients > 0 ? effect + $"\nСвязано стволов: {recipients}" : "Неактивен. Нет подходящего оружия рядом.\n" + effect;
        }

        private string WeaponTooltip(TelekineticItem item, TelekineticBuild layout, bool listLinks,
            WeaponModifiers modifiers, CapturedAttack attack)
        {
            var impact = attack.Impact;
            bool contact = item.Kind == TelekineticPart.Saw;
            string damageUnit = contact ? Text("constructor.contact") : attack.Profile.Pellets > 1 ? Text("constructor.pellet") : "";
            var lines = new List<string>();
            lines.Add(string.Format(Text("constructor.damage"), attack.Damage, damageUnit));
            if (attack.Profile.Pellets > 1)
                lines.Add(string.Format(Text("constructor.burst"), attack.Profile.Pellets, attack.Damage * attack.Profile.Pellets));
            lines.Add(string.Format(Text("constructor.rate"), attack.AttacksPerSecond));
            if (contact)
            {
                lines.Add(string.Format(Text("constructor.radius"), attack.Profile.ContactRadius));
                lines.Add(string.Format(Text("constructor.interval"), 1f / attack.AttacksPerSecond));
            }
            else lines.Add(string.Format(Text("constructor.range"), attack.Profile.Range));
            if (attack.Volleys > 1) lines.Add($"{(contact ? "Ударов" : "Залпов")} за атаку: {attack.Volleys}");
            if (attack.Ricochets > 0) lines.Add($"Рикошеты: +{attack.Ricochets}");
            if (!contact && attack.Profile.BodyPierces > 1) lines.Add(string.Format(Text("constructor.piercing"), attack.Profile.BodyPierces));
            if (impact.SplashDamage > 0) lines.Add($"Урон по области: {impact.SplashDamage:0.##} ({impact.SplashRadius:0.##} м)");
            if (impact.ChainDamage > 0) lines.Add($"Урон по цепи: {impact.ChainDamage:0.##} ({impact.ChainRadius:0.##} м)");
            if (modifiers.CritBonus > 0) lines.Add($"Критический урон: ×{modifiers.CritMultiplier:0.##}");
            if (impact.Slow < 1) lines.Add($"Замедление: {1 - impact.Slow:P0} на {impact.SlowSeconds:0.##} с" +
                (impact.Slow <= MinSlowFactor ? " · предел" : ""));
            if (attack.Profile.BypassShields) lines.Add(Text("constructor.bypass"));
            if (attack.Profile.Knockback > 0) lines.Add(string.Format(Text("constructor.knock"), attack.Profile.Knockback) +
                (attack.Profile.Knockback >= MaxKnockback ? " · " + Text("constructor.cap") : ""));
            if (attack.Echoes > 0)
            {
                lines.Add($"Повторов: {attack.Echoes} · через {Modules.EchoDelay:0.##} с");
                lines.Add("Урон Эхо: " + string.Join(" + ", attack.EchoFractions.Select(f => $"{f * attack.Damage:0.##}")) + damageUnit);
            }
            if (attack.Impact.Links != null)
                lines.Add($"LINK: до +{LinkBonus(attack):0.##}, если этот ствол попал первым");
            if (Suppressed)
            {
                lines.Add("Модули подавлены");
                return string.Join("\n", lines);
            }
            if (!listLinks) return string.Join("\n", lines);
            foreach (var module in LinkedModules(item, layout))
            {
                if (ModuleFactor(module) == 0) continue;
                string name = ItemName(module, showFirstLevel: true);
                float energy = ModuleEnergyBonus(module, layout);
                lines.Add(energy > 0 ? $"{name} · ENERGY +{energy:P0}" : name);
            }
            return string.Join("\n", lines);
        }

        private Vector2 ToUi(Vector2 cell) => BoardCenter + new Vector2(cell.x, -cell.y) * CellSize;
        private Rect CellRect(Vector2Int p) => new(ToUi(p) - Vector2.one * (CellSize * .5f), Vector2.one * CellSize);

        private bool PointerCell(Vector2 mouse, out Vector2Int p)
        {
            Vector2 delta = (mouse - BoardCenter) / CellSize;
            p = new Vector2Int(Mathf.FloorToInt(delta.x + .5f), -Mathf.FloorToInt(delta.y + .5f));
            return InsideUnlocked(p);
        }

        private void DrawOrientedIcon(Vector2 point, float size, TelekineticItem item)
        {
            var matrix = GUI.matrix;
            if (item.IsWeapon) RotateUiAroundPivot(-item.Heading, point);
            DrawIcon(new Rect(point - Vector2.one * (size * .5f), Vector2.one * size), item.Kind);
            GUI.matrix = matrix;
        }

        private static void RotateUiAroundPivot(float angle, Vector2 pivot)
        {
            // Rotate in constructor coordinates before applying the Game View scale and offset.
            GUI.matrix = GUI.matrix * Matrix4x4.TRS(pivot, Quaternion.Euler(0, 0, angle), Vector3.one)
                * Matrix4x4.Translate(-pivot);
        }

        private void DrawFootprint(TelekineticItem item, Color fill, Color border, float width)
        {
            for (int i = 0; i < item.CellCount; i++)
            {
                var cell = item.Cell(i);
                if (!InsideUnlocked(cell)) continue;
                var rect = CellRect(cell);
                bool up = !item.Contains(cell + Vector2Int.up), down = !item.Contains(cell + Vector2Int.down);
                bool left = !item.Contains(cell + Vector2Int.left), right = !item.Contains(cell + Vector2Int.right);
                if (up) rect.yMin += FootprintInset;
                if (down) rect.yMax -= FootprintInset;
                if (left) rect.xMin += FootprintInset;
                if (right) rect.xMax -= FootprintInset;
                Fill(rect, fill);
                if (up) Fill(new Rect(rect.x, rect.y, rect.width, width), border);
                if (down) Fill(new Rect(rect.x, rect.yMax - width, rect.width, width), border);
                if (left) Fill(new Rect(rect.x, rect.y, width, rect.height), border);
                if (right) Fill(new Rect(rect.xMax - width, rect.y, width, rect.height), border);
            }
        }

        private static Rect Inset(Rect rect, float inset) => new(rect.position + Vector2.one * inset, rect.size - Vector2.one * (inset * 2));

        private static void Fill(Rect rect, Color color)
        {
            var old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void Border(Rect rect, Color color, float width)
        {
            Fill(new Rect(rect.x, rect.y, rect.width, width), color);
            Fill(new Rect(rect.x, rect.yMax - width, rect.width, width), color);
            Fill(new Rect(rect.x, rect.y, width, rect.height), color);
            Fill(new Rect(rect.xMax - width, rect.y, width, rect.height), color);
        }

        private static void Link(Vector2 a, Vector2 b, Color color, float width)
        {
            var matrix = GUI.matrix;
            var delta = b - a;
            RotateUiAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - width * .5f, delta.magnitude, width), color);
            GUI.matrix = matrix;
        }

        // Draw world-anchored warnings through the same game camera and HUD scale as combat.
        private Vector2 HudPoint(Camera camera, Vector2 world)
        {
            Vector2 screen = camera.WorldToScreenPoint(world);
            var offset = new Vector2(Screen.width - UiWidth * UiScale, Screen.height - UiHeight * UiScale) * .5f;
            return (new Vector2(screen.x, Screen.height - screen.y) - offset) / UiScale;
        }

        private void DrawCountdown(Vector2 center, TelekineticPart kind, float remaining, float duration)
        {
            var color = PartColor(kind);
            var box = new Rect(Mathf.Round(center.x) - 26, Mathf.Round(center.y) - 12, 52, 24);
            Fill(box, new Color(.018f, .036f, .067f, .92f));
            DrawIcon(new Rect(box.x + 1, box.y + 1, 20, 20), kind);
            var old = levelStyle.normal.textColor;
            levelStyle.normal.textColor = color;
            GUI.Label(new Rect(box.x + 20, box.y, 30, 20), (Mathf.Ceil(remaining * 10) / 10).ToString("0.0"), levelStyle);
            levelStyle.normal.textColor = old;
            Fill(new Rect(box.x, box.yMax - 3, box.width * Mathf.Clamp01(remaining / duration), 3), color);
        }

        private readonly Dictionary<EnemyHealth, int> markRows = new();

        private void DrawAttackTimers(Camera camera)
        {
            // A stationary battery can schedule several repeats on top of each other.
            // Show the next one at each point, without merging the actual attacks.
            for (int i = 0; i < echoes.Count; i++)
            {
                var echo = echoes[i];
                bool overlaps = false;
                for (int j = 0; j < i; j++)
                    if ((echoes[j].Point - echo.Point).sqrMagnitude < .36f) { overlaps = true; break; }
                if (overlaps) continue;
                var point = HudPoint(camera, echo.Point);
                var matrix = GUI.matrix;
                RotateUiAroundPivot(-Vector2.SignedAngle(Vector2.right, echo.Direction), point);
                var icon = GetItemIcon(echo.Attack.Item.Kind);
                bool disk = echo.Attack.Item.Kind == TelekineticPart.Saw;
                float pixels = camera.orthographicSize > 0 ? camera.pixelHeight / (2 * camera.orthographicSize * UiScale) : FullGridStep;
                float size = disk ? echo.Attack.Profile.ContactRadius * 2 * pixels : .84f * pixels;
                DrawSprite(new Rect(point - Vector2.one * (size * .5f), Vector2.one * size), icon.Sprite,
                    new Color(.68f, .83f, 1, .53f));
                if (!disk) Link(point + Vector2.right * size * .5f, point + Vector2.right * size,
                    new Color(.68f, .83f, 1, .7f), 2);
                GUI.matrix = matrix;
                DrawCountdown(point + Vector2.up * (size * .5f + 12), TelekineticPart.Echo,
                    echo.Due - CombatSeconds, Modules.EchoDelay);
            }
            markRows.Clear();
            foreach (var mark in linkMarks)
            {
                if (mark.Target == null || mark.Target.IsDead) continue;
                markRows.TryGetValue(mark.Target, out int row);
                markRows[mark.Target] = row + 1;
                // Floating damage occupies the space over the enemy's head.
                DrawCountdown(HudPoint(camera, mark.Target.transform.position) + Vector2.up * (row * 25 + 18),
                    TelekineticPart.Link, mark.Until - CombatSeconds, TelekineticModuleTuning.LinkSeconds);
            }
            foreach (var target in slowed.Keys)
            {
                if (target == null || target.IsDead) continue;
                Vector2 center = HudPoint(camera, target.transform.position) +
                    new Vector2(markRows.ContainsKey(target) ? -38 : 0, 18);
                DrawIcon(new Rect(center - Vector2.one * 11, Vector2.one * 22), TelekineticPart.Slow);
            }
        }

        private void DrawGlitchMark(Vector2 point, bool boost)
        {
            // Different silhouettes during both phases. The line counts down to the
            // pulse or to recovery, even when combat is paused in the constructor.
            bool warning = GlitchWarning;
            var color = boost ? Good : Bad;
            var box = new Rect(Mathf.Round(point.x) + 7, Mathf.Round(point.y) - 30, 24, 24);
            Fill(box, new Color(.015f, .022f, .05f, .96f));
            Border(box, warning ? new Color(1f, .84f, .32f) : color, warning ? 1 : 2);
            var p = box.center;
            if (boost)
            {
                Link(p + Vector2.left * 7, p + Vector2.right * 7, color, 3);
                Link(p + Vector2.down * 7, p + Vector2.up * 7, color, 3);
            }
            else
            {
                Border(Inset(box, 6), color, 2);
                Link(p + new Vector2(-8, 8), p + new Vector2(8, -8), color, 3);
            }
            float remaining = warning ? GlitchPeriod - glitchClock : 1 - glitchClock / GlitchDuration;
            Fill(new Rect(box.x, box.yMax + 1, box.width * Mathf.Clamp01(remaining), 3), warning ? Color.yellow : color);
        }

        private void DrawCombatHud()
        {
            var camera = station.InputOwner.PointerCamera;
            if (camera == null || Event.current.type != EventType.Repaint) return;
            DrawAttackTimers(camera);
            foreach (var item in Build.Items)
            {
                if (item.IsWeapon && FieldRate(item) > 1)
                {
                    var point = HudPoint(camera, views[item.Id].transform.position) + Vector2.up * 32;
                    for (int i = 0; i < 2; i++, point.y += 7)
                    {
                        Link(point + new Vector2(-8, 5), point, PartColor(TelekineticPart.FR), 3);
                        Link(point + new Vector2(8, 5), point, PartColor(TelekineticPart.FR), 3);
                    }
                }
                if (Suppressed && (item.IsModule || item.Kind == TelekineticPart.Energy))
                {
                    var p = HudPoint(camera, views[item.Id].transform.position);
                    Link(p - Vector2.one * 10, p + Vector2.one * 10, Color.red, 3);
                    Link(p + new Vector2(-10, 10), p + new Vector2(10, -10), Color.red, 3);
                }
            }
            foreach (var pair in pairs)
            {
                if (pair.Boost != null) DrawGlitchMark(HudPoint(camera, views[pair.Boost.Id].transform.position), true);
                if (pair.Block != null) DrawGlitchMark(HudPoint(camera, views[pair.Block.Id].transform.position), false);
            }
            string text = pairs.Count > 0
                ? LocalizationService.Instance.Get(GlitchWarning ? "world.anomaly.glitch.warning" : "world.anomaly.glitch.active")
                : zone != null ? zone.Presentation.Title : null;
            if (!string.IsNullOrEmpty(text)) GUI.Label(new Rect(36, 705, 650, 28), text, smallStyle);
        }
    }
}
