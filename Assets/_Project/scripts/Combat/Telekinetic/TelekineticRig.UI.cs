using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        private const float UiWidth = 1600, UiHeight = 900, FullGridStep = 62, FootprintInset = 5;
        // Keep the active grid near the full height of its bay at all three expansion stages.
        private float CellSize => Build.AvailableRadius switch { 2 => 104, 3 => 76, _ => FullGridStep };
        private static readonly Vector2 BoardCenter = new(800, 441);
        private static readonly Rect PreviewBounds = Inset(AreaRect(TelekineticBuild.Radius, FullGridStep), -10);
        private static readonly Color Cyan = new(.35f, .88f, 1);
        private static readonly Color Good = new(.31f, 1, .71f);
        private static readonly Color Bad = new(1, .34f, .32f);
        private static readonly Color Amber = new Color32(255, 196, 79, 255);
        private static readonly Color Steel = new Color32(89, 107, 111, 255);
        private static readonly Color Brass = new Color32(72, 56, 34, 255);
        private static readonly Color AreaBorder = new Color32(126, 158, 158, 255);
        private static readonly Color OpenTile = new Color32(17, 28, 33, 255);

        private readonly Dictionary<Vector2Int, TelekineticItem> occupiedCells = new();
        private readonly HashSet<Vector2Int> frontier = new();
        private readonly HashSet<Vector2Int> legalDropTargets = new();
        private TelekineticItem legalDropItem;
        private Vector2Int legalDropOffset;
        private int legalDropTurns, legalDropAim;

        private void RefreshLegalDropTargets()
        {
            if (held == legalDropItem && heldOffset == legalDropOffset &&
                heldTurns == legalDropTurns && heldAim == legalDropAim) return;
            legalDropItem = held;
            legalDropOffset = heldOffset;
            legalDropTurns = heldTurns;
            legalDropAim = heldAim;
            legalDropTargets.Clear();
            if (held == null) return;
            int radius = Build.AvailableRadius;
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                var cell = new Vector2Int(x, y);
                if (InsideUnlocked(cell) && (DirectedWeaponMerge && IsMergeTarget(Build.At(cell), held) || Build.PreviewDrop(held, cell - heldOffset, heldTurns, heldAim, out _)))
                    legalDropTargets.Add(cell);
            }
        }
        private bool boardCacheValid;
        private readonly List<TelekineticItem> inspectedLinks = new(8);
        private GUIStyle smallStyle, actionStyle, levelStyle;
        private Vector2 pickupPoint, heldPointer;
        private Vector2Int heldOffset;
        private int heldTurns, heldAim;
        private TelekineticBuild preview;
        private Vector2Int previewAnchor;
        private GameLanguage previewLanguage;
        private bool previewValid;
        private string previewTitle, previewEffects;
        private bool moving, canStowHeld;
        private TelekineticItem hovered, flashed;
        private float flashAt, rejectedAt = -10;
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
            actionStyle = new GUIStyle(smallStyle) { fontSize = 20 };
            levelStyle = new GUIStyle(actionStyle) { fontSize = 14, fontStyle = FontStyle.Bold, padding = new RectOffset() };
            levelStyle.normal.textColor = Good;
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
            if (!focused && Editing) CancelSelection();
        }

        private void ResetBoardFeedback()
        {
            flashed = null;
            rejectedAt = -10;
        }

        private void DrawConstructor()
        {
            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            if (mergeKeep != null && e.type != EventType.Repaint)
            {
                DrawWeaponMergeConfirmation();
                return;
            }
            hovered = null;
            if (held != null && e.type == EventType.MouseDrag)
            {
                heldPointer = mouse;
                moving |= (mouse - pickupPoint).sqrMagnitude >= 16;
            }

            // The held object follows the last drag position, including on repaint.
            if (held != null && moving && e.type == EventType.Repaint) mouse = heldPointer;
            bool onBoard = PointerCell(mouse, out var cell);
            if (onBoard) hovered = Build.At(cell);
            else
            {
                var stock = panelView.StockAt(mouse);
                if (stock != null)
                {
                    if (held == null || DirectedWeaponMerge) hovered = stock.At(mouse);
                    if (e.type == EventType.ScrollWheel)
                    {
                        stock.Scroll(e.delta.y);
                        e.Use();
                    }
                }
            }
            if (mergeKeep == null) HandleConstructorInput(e, cell, onBoard);
            if (!Editing) return;

            if (held != null && moving && e.type == EventType.Repaint)
            {
                PointerCell(heldPointer, out var target);
                if (DirectedWeaponMerge && IsMergeTarget(hovered, held))
                {
                    preview = null;
                    previewValid = false;
                }
                else UpdatePreview(target - heldOffset);
            }
            bool showingPreview = held != null && moving && previewValid && e.type == EventType.Repaint;
            var layout = showingPreview ? preview : Build;
            var focus = showingPreview ? preview.At(previewAnchor) : held ?? hovered ?? selected;
            if (e.type == EventType.Repaint)
            {
                RefreshBoard(layout);
                var inspected = focus;
                if (focus == null && !merging)
                {
                    inspected = layout.Items.FirstOrDefault(item => item.IsWeapon);
                    if (!Build.HasPermanentField) focus = inspected;
                }
                if (!layout.IsInstalled(focus)) focus = null;
                inspectedLinks.Clear();
                if (focus != null)
                    foreach (var item in layout.Items)
                        if (TelekineticBuild.Adjacent(item, focus) && ActiveConnection(item, focus))
                            inspectedLinks.Add(item);
                DrawBoard(layout, focus);
                if (Build.HasPermanentField && held != null)
                    foreach (var target in legalDropTargets)
                        Border(Inset(CellRect(target), 3), Good, 2);
                if (Build.HasPermanentField && held == null && hovered == null && frontier.Contains(cell) && onBoard)
                    Border(Inset(CellRect(cell), 3), Cyan, 2);
                panelView.Inspect(layout, inspected, inspectedLinks);
                PresentPanel(mouse);
            }

            if (held != null && moving)
            {
                PointerCell(heldPointer, out var heldCell);
                DrawHeld(heldPointer, heldCell);
            }
            if (mergeKeep != null) DrawWeaponMergeConfirmation();
        }

        private void PresentPanel(Vector2 mouse)
        {
            bool dragging = held != null && moving;
            var target = dragging && !heldFromReserve ? panelView.Stock(held.IsWeapon) : null;
            panelView.PresentStock(hovered, held, DirectedWeaponMerge && dragging ? held : merging ? selected : null, target, canStowHeld, mouse);
            panelView.Actions(AutoRotate, held == null ? selected : null, merging);
            if (dragging && DirectedWeaponMerge && IsMergeTarget(hovered, held))
                panelView.Notice(Text("constructor.dragMergeReady"));
            else if (dragging && previewValid)
                panelView.Notice(previewTitle, previewEffects == Text("constructor.same") ? null : previewEffects);
            else if (dragging && preview != null && PreviewBounds.Contains(heldPointer))
                panelView.Notice(held.Footprint.Any(offset => previewAnchor + TelekineticItem.RotateOffset(offset, heldTurns) == Vector2Int.zero)
                    ? Text("constructor.cellCore") : preview.Message, error: true);
            else if (Time.unscaledTime - rejectedAt < 2.4f)
                panelView.Notice(rejection, error: true);
            else if (merging)
                panelView.Notice(Text(Build.HasPermanentField ? "constructor.weaponPairHint" : "constructor.pairHint"));
            else if (Build.HasPermanentField && held == null && hovered == null && TryGetCellHint(mouse, out string hint))
                panelView.Notice(hint);
            else if (TutorialController.Active?.Step == TutorialStep.OrbitalPlacement)
                panelView.Notice(Text("tutorial.rigPlacement"));
            else if (held == null && selected == null && panelView.MergeHint != null)
                panelView.Notice(panelView.MergeHint);
            else if (Build.HasPermanentField && held == null && hovered == null && selected == null)
                panelView.Notice(Text(Build.Reserve.Count > 0 ? "constructor.reserveMove" : "constructor.reserveEarn"));
            else
                panelView.Notice(null);
        }

        private bool TryGetCellHint(Vector2 mouse, out string hint)
        {
            hint = null;
            if (!AreaRect(Build.AvailableRadius, CellSize).Contains(mouse)) return false;
            bool unlocked = PointerCell(mouse, out var cell);
            hint = Text(cell == Vector2Int.zero ? "constructor.cellCore" :
                !unlocked ? "constructor.cellLocked" :
                frontier.Contains(cell) ? "constructor.cellAvailable" : "constructor.cellDisconnected");
            return true;
        }

        private void RefreshBoard(TelekineticBuild layout)
        {
            bool cache = Build.HasPermanentField && layout == Build;
            if (cache && boardCacheValid) return;
            boardCacheValid = cache;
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
        }

        private static int CellRing(Vector2Int cell) => Mathf.Max(Mathf.Abs(cell.x), Mathf.Abs(cell.y));
        private bool InsideUnlocked(Vector2Int cell) => cell == Vector2Int.zero || Build.IsUnlockedCell(cell);

        private static Rect AreaRect(int radius, float step)
        {
            float size = (radius * 2 + 1) * step;
            return new Rect(BoardCenter - Vector2.one * (size * .5f), Vector2.one * size);
        }

        private static Rect ClipToBoard(Rect tile) => Rect.MinMaxRect(
            Mathf.Max(PreviewBounds.xMin, tile.xMin), Mathf.Max(PreviewBounds.yMin, tile.yMin),
            Mathf.Min(PreviewBounds.xMax, tile.xMax), Mathf.Min(PreviewBounds.yMax, tile.yMax));

        private void DrawBoard(TelekineticBuild layout, TelekineticItem focus)
        {
            float now = Time.unscaledTime;
            bool placing = Build.HasPermanentField && held != null;
            if (placing) RefreshLegalDropTargets();
            panelView.ShowGrid(Build.AvailableRadius, CellSize, frontier, placing ? legalDropTargets : null);

            foreach (var item in layout.Items)
            {
                bool projected = layout == preview && item.Id == held.Id;
                bool lifted = held == item && moving;
                float flash = item == flashed ? 1 - Mathf.Clamp01((now - flashAt) * 3) : 0;
                bool candidate = DirectedWeaponMerge && moving && IsMergeTarget(item, held) || merging && IsMergeTarget(selected, item);
                bool inspecting = item == focus || inspectedLinks.Contains(item);
                Color outline = projected || candidate ? Good :
                    DirectedWeaponMerge ? (item == selected ? Amber : inspecting ? Cyan : UsesQuality(item) ? QualityColor(item.Level) : ItemFrameTint(layout, item)) :
                    inspecting ? Amber : item == selected ? Cyan : FrameTint(item.Kind);
                Color plate = UsesQuality(item) ? Color.Lerp(PlateTint(item.Kind), QualityColor(item.Level), .105f) : PlateTint(item.Kind);
                Color fill = Color.Lerp(inspecting ? Brass : plate, Good, flash * .52f);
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
                if (item.Level > 1 || UsesQuality(item))
                {
                    var badge = new Rect(CellRect(item.Position).min + Vector2.one * 2, new Vector2(21, 18));
                    Fill(badge, OpenTile);
                    Border(badge, AreaBorder, 1);
                    var previousColor = levelStyle.normal.textColor;
                    if (UsesQuality(item)) levelStyle.normal.textColor = QualityColor(item.Level);
                    GUI.Label(badge, TelekineticBuild.Roman(item.Level), levelStyle);
                    levelStyle.normal.textColor = previousColor;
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
        private void HandleConstructorInput(Event e, Vector2Int cell, bool onBoard)
        {
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && hovered != null:
                    if (merging) FinishMerge(hovered);
                    else BeginHold(hovered, onBoard ? cell : hovered.Position, !onBoard, e.mousePosition);
                    e.Use();
                    break;

                case EventType.MouseDown when e.button == 0 && held == null && Build.HasPermanentField &&
                    (onBoard || AreaRect(Build.AvailableRadius, CellSize).Contains(e.mousePosition)):
                    CancelSelection();
                    rejectedAt = -10;
                    e.Use();
                    break;

                case EventType.MouseUp when e.button == 0 && held != null:
                    FinishHold(e.mousePosition, cell, onBoard);
                    e.Use();
                    break;

                case EventType.ScrollWheel when !UsesDirectedAim && onBoard && held?.IsWeapon == true:
                    heldAim = (heldAim + (e.delta.y > 0 ? 7 : 1)) % 8;
                    moving = true;
                    preview = null;
                    e.Use();
                    break;

                case EventType.ScrollWheel when !UsesDirectedAim && onBoard && held == null && selected?.IsWeapon == true:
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
                        case KeyCode.M when held == null && !DirectedWeaponMerge: ToggleMerge(); break;
                        case KeyCode.F when !UsesDirectedAim: AutoRotate = !AutoRotate; break;
                        default: return;
                    }
                    e.Use();
                    break;
            }
        }

        private void BeginHold(TelekineticItem item, Vector2Int cell, bool fromReserve, Vector2 mouse)
        {
            held = item;
            legalDropItem = null;
            selected = fromReserve && !Build.HasPermanentField ? null : item;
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
            if ((mouse - pickupPoint).sqrMagnitude < 16) return;
            if (DirectedWeaponMerge)
            {
                var target = onBoard ? Build.At(cell) : panelView?.StockAt(mouse)?.At(mouse);
                if (TryOfferWeaponMerge(target, item)) return;
            }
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
            else if (panelView.Stock(item.IsWeapon).Contains(mouse))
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
            var language = LocalizationService.Instance.CurrentLanguage;
            if (preview != null && previewAnchor == anchor && previewLanguage == language) return;
            previewAnchor = anchor;
            previewLanguage = language;
            previewValid = Build.PreviewDrop(held, anchor, heldTurns, heldAim, out preview);
            if (!previewValid) return;

            var projected = preview.At(anchor);
            TelekineticItem exchanged = null;
            for (int i = 0; i < projected.CellCount; i++)
                if (Build.At(projected.Cell(i)) is { } current && current != held) { exchanged = current; break; }
            previewTitle = ItemName(projected, !Build.HasPermanentField);
            if (exchanged != null)
                previewTitle += "   ·   " + string.Format(Text(heldFromReserve ? "constructor.swapStock" : "constructor.swapGrid"), ItemName(exchanged, !Build.HasPermanentField));
            if (!UsesDirectedAim && projected.IsWeapon && projected.Kind != TelekineticPart.Saw)
                previewTitle += $"   ·   {Mathf.Repeat(projected.Heading, 360):0.#}°";
            if (projected.IsModule)
            {
                int count = CountWeapons(projected, preview);
                previewTitle += "   ·   " + (Suppressed ? Text("constructor.moduleSuppressed") :
                    projected.Kind == TelekineticPart.Link && count < 2 ? string.Format(Text("constructor.moduleNeedsTwo"), count) :
                    string.Format(Text("constructor.moduleRecipients"), count));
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
                if (!UsesDirectedAim && item.IsWeapon && item.Kind != TelekineticPart.Saw)
                {
                    float angle = ConstructorHeading(item) * Mathf.Deg2Rad;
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
                return;
            }

            if (PreviewBounds.Contains(mouse) && !(DirectedWeaponMerge && IsMergeTarget(hovered, held)))
            {
                var ghost = new TelekineticItem(0, held.Kind, cell - heldOffset, heldTurns);
                DrawFootprint(ghost, new Color(Bad.r, Bad.g, Bad.b, .19f), Bad, 2);
                for (int i = 0; i < ghost.CellCount; i++)
                    if (!InsideUnlocked(ghost.Cell(i))) DrawOutsidePreviewCell(ghost.Cell(i));
            }

            Vector2 handCenter = new(Mathf.Min(mouse.x + 25, UiWidth - 24), Mathf.Min(mouse.y + 25, UiHeight - 24));
            Rect hand = new(handCenter - Vector2.one * 21, Vector2.one * 42);
            Fill(hand, new Color(.035f, .075f, .104f, .95f));
            Border(hand, held.IsWeapon ? Cyan : PartColor(held.Kind), 1);
            DrawIcon(Inset(hand, 4), held);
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

        internal bool IsMergeTarget(TelekineticItem source, TelekineticItem target) => DirectedWeaponMerge
            ? Build.CanMergeQuality(source, target) : TelekineticBuild.IsMergePair(source, target);

        internal bool CanStartMerge(TelekineticItem selection) => !DirectedWeaponMerge &&
            selection != null && selection.CanMerge && selection.Level < 3;

        internal void ToggleMerge()
        {
            merging = !DirectedWeaponMerge && !merging && CanStartMerge(selected);
            rejectedAt = -10;
        }

        private void FinishMerge(TelekineticItem target)
        {
            bool merged = Merge(selected, target);
            Feedback(selected, merged);
            if (merged) merging = false;
            else if (Build.HasPermanentField) rejection = Text("constructor.weaponMergeInvalid");
        }

        // Dropping on a matching part preserves its position; no live inventory mutation
        // is allowed until the modal's explicit confirmation.
        private bool TryOfferWeaponMerge(TelekineticItem target, TelekineticItem donor)
        {
            if (target == null || donor == null || target == donor || !UsesQuality(target) ||
                target.Kind != donor.Kind || target.Level != donor.Level || target.Level >= 3) return false;
            if (!Build.PreviewQualityMerge(target, donor, out var proposal))
            {
                rejectedAt = Time.unscaledTime;
                rejection = Text("constructor.weaponMergeInvalid");
                return true;
            }
            mergeKeep = target;
            mergeConsume = donor;
            mergeProposal = proposal;
            selected = target;
            preview = null;
            previewValid = moving = false;
            panelView?.SetMergeModal(true);
            return true;
        }

        private void ClearWeaponMerge()
        {
            if (mergeKeep != null) panelView?.SetMergeModal(false);
            mergeKeep = mergeConsume = null;
            mergeProposal = null;
        }

        private string MergeGridCountText()
        {
            if (mergeProposal == null || !Build.IsInstalled(mergeConsume)) return null;
            return string.Format(Text("constructor.count"), Build.Items.Count(w => w.IsWeapon),
                mergeProposal.Items.Count(w => w.IsWeapon));
        }

        private bool ResolveWeaponMerge(bool confirmed)
        {
            var target = mergeKeep;
            var donor = mergeConsume;
            ClearWeaponMerge();
            if (target == null || !confirmed) return false;
            bool changed = Build.CanMergeQuality(target, donor) && Merge(target, donor);
            if (changed) selected = target;
            Feedback(target, changed, target.Level == 3 ? AudioCueId.MergeComplete : AudioCueId.ModuleInstall);
            if (!changed) rejection = Text("constructor.weaponMergeInvalid");
            return changed;
        }

        private string ModuleUpgradeValue(TelekineticItem item)
        {
            var m = new WeaponModifiers();
            AddModuleEffect(ref m, item, ModuleStrength(item), 1f);
            if (item.Kind == TelekineticPart.RIC) return m.Ricochets.ToString();
            if (item.Kind == TelekineticPart.Pierce) return Mathf.RoundToInt(Modules.PierceBodies * m.PierceStrength).ToString();
            float fraction = item.Kind switch
            {
                TelekineticPart.DMG => m.DamageBonus,
                TelekineticPart.FR => m.RateBonus,
                TelekineticPart.Splash => m.SplashFraction,
                TelekineticPart.Chain => m.ChainFraction,
                TelekineticPart.Slow => Mathf.Min(m.SlowReduction, 1 - MinSlowFactor),
                TelekineticPart.Knock => Mathf.Clamp01(m.Knockback / MaxKnockback),
                TelekineticPart.Echo => m.EchoFractions[0],
                TelekineticPart.Link => m.Links[0].Fraction,
                _ => 0
            };
            return fraction.ToString("0.#%");
        }

        private void DrawWeaponMergeConfirmation()
        {
            if (mergeKeep == null) return;
            var target = mergeKeep;
            var upgraded = mergeProposal.Items.Concat(mergeProposal.Reserve).First(item => item.Id == target.Id);
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                Fill(new Rect(0, 0, UiWidth, UiHeight), new Color(0, 0, 0, .74f));
                var window = new Rect(475, 240, 650, 400);
                Fill(window, OpenTile);
                Border(window, Cyan, 2);
                GUI.Label(new Rect(495, 258, 610, 42), Text(target.IsModule ? "constructor.mergeModuleTitle" : "constructor.mergeTitle"), actionStyle);
                var oldColor = actionStyle.normal.textColor;
                void Card(Rect r, TelekineticItem item)
                {
                    Fill(r, PlateTint(item.Kind));
                    Border(r, QualityColor(item.Level), 2);
                    DrawIcon(new Rect(r.x + 14, r.y + 8, r.width - 28, 72), item);
                    actionStyle.normal.textColor = QualityColor(item.Level);
                    GUI.Label(new Rect(r.x, r.y + 82, r.width, 30), ItemName(item, true), actionStyle);
                    actionStyle.normal.textColor = oldColor;
                }
                Card(new Rect(525, 311, 205, 118), target);
                GUI.Label(new Rect(742, 342, 116, 52), "×2  →", actionStyle);
                Card(new Rect(870, 311, 205, 118), upgraded);
                if (target.IsModule)
                {
                    GUI.Label(new Rect(500, 449, 600, 32),
                        string.Format(Text("constructor.upgrade." + target.Kind), ModuleUpgradeValue(target), ModuleUpgradeValue(upgraded)), actionStyle);
                    int count = mergeProposal.IsInstalled(upgraded) ? CountWeapons(upgraded, mergeProposal) : 0;
                    string hint = upgraded.Kind == TelekineticPart.Link && count < 2
                        ? "constructor.moduleNeedsTwo" : "constructor.moduleRecipients";
                    GUI.Label(new Rect(500, 490, 600, 40), string.Format(Text(hint), count), smallStyle);
                }
                else
                {
                    var before = DescribeAttack(target, Build.IsInstalled(target) ? ActiveModifiers(target, Build) : new WeaponModifiers());
                    var after = DescribeAttack(upgraded, mergeProposal.IsInstalled(upgraded) ? ActiveModifiers(upgraded, mergeProposal) : new WeaponModifiers());
                    GUI.Label(new Rect(500, 449, 600, 32),
                        string.Format(Text("constructor.mergeDamage"), before.Damage, after.Damage), actionStyle);
                    GUI.Label(new Rect(500, 484, 600, 32),
                        string.Format(Text("constructor.mergeRange"), before.Profile.Range, after.Profile.Range), actionStyle);
                    var countText = MergeGridCountText();
                    if (countText != null)
                        GUI.Label(new Rect(500, 519, 600, 30), countText, smallStyle);
                }
            }
            var cancel = new Rect(525, 554, 255, 54);
            var confirm = new Rect(820, 554, 255, 54);
            if (e.type == EventType.Repaint)
            {
                Fill(cancel, new Color(.13f, .22f, .26f));
                Border(cancel, AreaBorder, 1);
                Fill(confirm, confirm.Contains(e.mousePosition) ? new Color(.18f, .57f, .57f) : new Color(.10f, .34f, .37f));
                Border(confirm, Cyan, 2);
            }
            if (GUI.Button(cancel, Text("constructor.mergeCancel"), actionStyle)) ResolveWeaponMerge(false);
            else if (GUI.Button(confirm, Text("constructor.mergeConfirm"), actionStyle)) ResolveWeaponMerge(true);
            else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                ResolveWeaponMerge(false);
                e.Use();
            }
            else if (e.type is EventType.MouseDown or EventType.MouseUp or EventType.MouseDrag or EventType.ScrollWheel)
                e.Use();
        }

        internal void StowSelected()
        {
            if (selected == null || held != null || !Build.IsInstalled(selected)) return;
            if (Remove(selected))
            {
                Feedback(selected, true);
                CancelSelection();
            }
            else Feedback(selected, false);
        }

        private void Feedback(TelekineticItem item, bool changed, AudioCueId cue = AudioCueId.UIConfirm)
        {
            if (changed)
            {
                Flash(item);
                AudioService.Instance?.Play(cue);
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

        internal static string ItemName(TelekineticItem item, bool showFirstLevel = false)
        {
            string name = TelekineticBuild.LocalizedLabel(item.Kind);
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
                TelekineticPart.DMG => string.Format(Text("constructor.effect.DMG"), modifier.DamageBonus),
                TelekineticPart.FR => string.Format(Text("constructor.effect.FR"), modifier.RateBonus),
                TelekineticPart.Double => Text("constructor.effect.Double"),
                TelekineticPart.RIC => string.Format(Text("constructor.effect.RIC"), modifier.Ricochets),
                TelekineticPart.Energy => string.Format(Text("constructor.effect.Energy"), Modules.EnergyBonus * item.Level),
                TelekineticPart.Pierce => string.Format(Text("constructor.effect.Pierce"), Mathf.RoundToInt(Modules.PierceBodies * modifier.PierceStrength)),
                TelekineticPart.Splash => string.Format(Text("constructor.effect.Splash"), modifier.SplashFraction, Modules.SplashRadius),
                TelekineticPart.Chain => string.Format(Text("constructor.effect.Chain"), modifier.ChainFraction, ChainMaxJumps),
                TelekineticPart.Crit => string.Format(Text("constructor.effect.Crit"), modifier.CritMultiplier),
                TelekineticPart.Slow => string.Format(Text("constructor.effect.Slow"), Mathf.Min(modifier.SlowReduction, 1 - MinSlowFactor), Modules.SlowSeconds, 1 - MinSlowFactor),
                TelekineticPart.Shred => Text("constructor.effect.Shred"),
                TelekineticPart.Knock => string.Format(Text("constructor.effect.Knock"), Mathf.Clamp01(modifier.Knockback / MaxKnockback), MaxKnockback),
                TelekineticPart.Echo => string.Format(Text("constructor.effect.Echo"), Modules.EchoDelay, modifier.EchoFractions?[0] ?? 0),
                TelekineticPart.Link => string.Format(Text("constructor.effect.Link"), TelekineticModuleTuning.LinkSeconds, modifier.Links?[0].Fraction ?? 0),
                _ => Text("constructor.effect.Frame")
            };
            if (!layout.IsInstalled(item)) return effect;
            if (Suppressed) return Text("constructor.moduleSuppressed");
            if (ModuleFactor(item) == 0) return LocalizationService.Instance.Get("world.anomaly.glitch.block");
            if (!item.IsModule) return effect;
            int recipients = CountWeapons(item, layout);
            if (item.Kind == TelekineticPart.Link && recipients < 2)
                return string.Format(Text("constructor.moduleNeedsTwo"), recipients) + "\n" + effect;
            if (!listLinks && recipients > 0) return effect;
            return recipients > 0 ? effect + "\n" + string.Format(Text("constructor.moduleRecipients"), recipients) : Text("constructor.moduleNoRecipient") + "\n" + effect;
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
            if (attack.Volleys > 1) lines.Add(string.Format(contact ? Text("constructor.hitsPerAttack") : Text("constructor.volleysPerAttack"), attack.Volleys));
            if (attack.Ricochets > 0) lines.Add(string.Format(Text("constructor.ricochets"), attack.Ricochets));
            if (!contact && attack.Profile.BodyPierces > 1) lines.Add(string.Format(Text("constructor.piercing"), attack.Profile.BodyPierces));
            if (impact.SplashDamage > 0) lines.Add(string.Format(Text("constructor.splashDamage"), impact.SplashDamage, impact.SplashRadius));
            if (impact.ChainDamage > 0) lines.Add(string.Format(Text("constructor.chainDamage"), impact.ChainDamage, impact.ChainRadius));
            if (modifiers.CritBonus > 0) lines.Add(string.Format(Text("constructor.critDamage"), modifiers.CritMultiplier));
            if (impact.Slow < 1) lines.Add(string.Format(Text("constructor.slowDamage"), 1 - impact.Slow, impact.SlowSeconds) +
                (impact.Slow <= MinSlowFactor ? " · " + Text("constructor.cap") : ""));
            if (attack.Profile.BypassShields) lines.Add(Text("constructor.bypass"));
            if (attack.Profile.Knockback > 0) lines.Add(string.Format(Text("constructor.knock"), attack.Profile.Knockback) +
                (attack.Profile.Knockback >= MaxKnockback ? " · " + Text("constructor.cap") : ""));
            if (attack.Echoes > 0)
            {
                lines.Add(string.Format(Text("constructor.echoCount"), attack.Echoes, Modules.EchoDelay));
                lines.Add(string.Format(Text("constructor.echoDamage"), string.Join(" + ", attack.EchoFractions.Select(f => $"{f * attack.Damage:0.##}")), damageUnit));
            }
            if (attack.Impact.Links != null)
                lines.Add(string.Format(Text("constructor.linkDamage"), LinkBonus(attack)));
            if (Suppressed)
            {
                lines.Add(Text("constructor.modulesSuppressed"));
                return string.Join("\n", lines);
            }
            if (!listLinks) return string.Join("\n", lines);
            foreach (var module in LinkedModules(item, layout))
            {
                if (ModuleFactor(module) == 0) continue;
                string name = ItemName(module, showFirstLevel: !Build.HasPermanentField);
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
            if (item.IsWeapon) RotateUiAroundPivot(-ConstructorHeading(item), point);
            DrawIcon(new Rect(point - Vector2.one * (size * .5f), Vector2.one * size), item);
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
