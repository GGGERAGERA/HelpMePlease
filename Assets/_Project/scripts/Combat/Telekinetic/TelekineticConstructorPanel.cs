using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Subject42.Combat.Telekinetic
{
    // Prefab layout for the constructor. The rig owns the drag, projection and inventory.
    public sealed class TelekineticConstructorPanel : MonoBehaviour
    {
        [System.Serializable]
        private struct Cell
        {
            public GameObject root;
            public GameObject available;
        }

        [System.Serializable]
        private struct Connection
        {
            public Image icon;
            public TextMeshProUGUI label;
        }

        [Header("Board")]
        [SerializeField] private GridLayoutGroup grid;
        [SerializeField] private Cell[] cells;
        [SerializeField] private Image portrait;
        [SerializeField] private TextMeshProUGUI size;
        [SerializeField] private TelekineticStockView weapons, modules;

        [Header("Inspection")]
        [SerializeField] private GameObject details;
        [SerializeField] private Image icon;
        [SerializeField] private TextMeshProUGUI itemName, angle, effect;
        [SerializeField] private TextMeshProUGUI linkCount, linkHint, bonus;
        [SerializeField] private Connection[] links;

        [Header("Actions")]
        [SerializeField] private Button close, rotate, stow, merge;
        [SerializeField] private TextMeshProUGUI rotationLabel, mergeLabel, status, changes;
        [SerializeField] private Color errorColor, hintColor;

        private TelekineticRig rig;
        private TelekineticItem inspected;
        private TelekineticBuild inspectedLayout;
        private int radius, inspectedAim;
        private Image[] boardTiles;
        private string displayedMask;
        private float displayedStep;
        private bool gridDirty = true;
        private bool autoRotate, pairing;
        private Color itemNameBase;

        private void Awake()
        {
            itemNameBase = itemName.color;
            boardTiles = new Image[cells.Length];
            for (int i = 0; i < cells.Length; i++) boardTiles[i] = cells[i].root.GetComponent<Image>();
            close.onClick.AddListener(() => rig.SetEditing(false));
            rotate.onClick.AddListener(() => rig.AutoRotate = !rig.AutoRotate);
            stow.onClick.AddListener(() => rig.StowSelected());
            merge.onClick.AddListener(() => rig.ToggleMerge());
        }

        internal void Open(TelekineticRig owner, TelekineticPart? awarded)
        {
            rig = owner;
            rotate.gameObject.SetActive(!owner.UsesDirectedAim);
            size.gameObject.SetActive(!owner.UsesDirectedAim);
            angle.gameObject.SetActive(!owner.UsesDirectedAim);
            portrait.sprite = owner.Character.GameplayIcon;
            Notice(null);
            Refresh();
            if (awarded.HasValue) Stock(TelekineticRig.WeaponKind(awarded.Value)).ShowLast();
            Actions(rig.AutoRotate, null, false);
        }

        private void OnEnable() => LocalizationService.Instance.LanguageChanged += LanguageChanged;

        private void OnDisable()
        {
            if (LocalizationService.Instance != null)
                LocalizationService.Instance.LanguageChanged -= LanguageChanged;
            inspected = null;
            inspectedLayout = null;
        }

        private void LanguageChanged(GameLanguage _) => Refresh();

        internal string MergeHint { get; private set; }

        private string FindMergeHint()
        {
            if (!rig.DirectedWeaponMerge || TutorialController.IsActive) return null;
            var build = rig.Build;
            // Keep the installed copy. A spare donor never breaks a connection.
            foreach (var donor in build.Reserve)
            {
                if (!donor.SupportsQuality || donor.Level >= 3) continue;
                foreach (var target in build.Items)
                    if (build.CanMergeQuality(target, donor))
                        return string.Format(Text("constructor.mergeInstalled"), TelekineticRig.ItemName(donor, true));
                foreach (var target in build.Reserve)
                    if (build.CanMergeQuality(target, donor))
                        return string.Format(Text("constructor.mergeReserve"), TelekineticRig.ItemName(donor, true));
            }
            foreach (var donor in build.Items)
                foreach (var target in build.Items)
                    if (build.CanMergeQuality(target, donor))
                        return string.Format(Text("constructor.mergeBoard"), TelekineticRig.ItemName(donor, true));
            return null;
        }

        internal void Refresh()
        {
            MergeHint = FindMergeHint();
            weapons.Refresh(rig, true);
            modules.Refresh(rig, false);
            inspectedLayout = null;
            gridDirty = true;
            autoRotate = !rig.AutoRotate;
            pairing = false;
            mergeLabel.text = "M   " + Text("constructor.merge");
        }

        private static string Text(string key) => LocalizationService.Instance.Get(key);

        internal TelekineticStockView Stock(bool weapon) => weapon ? weapons : modules;

        internal TelekineticStockView StockAt(Vector2 point) =>
            weapons.Contains(point) ? weapons : modules.Contains(point) ? modules : null;

        internal void PresentStock(TelekineticItem hovered, TelekineticItem held, TelekineticItem mergeSource,
            TelekineticStockView target, bool canDrop, Vector2 mouse)
        {
            weapons.Present(hovered, held, mergeSource, target == weapons, canDrop, target == weapons && weapons.Contains(mouse));
            modules.Present(hovered, held, mergeSource, target == modules, canDrop, target == modules && modules.Contains(mouse));
        }

        internal void ShowGrid(int activeRadius, float step, HashSet<Vector2Int> frontier, HashSet<Vector2Int> legalTargets = null)
        {
            int side = activeRadius * 2 + 1;
            string mask = rig.Build.PermanentField;
            bool layoutChanged = radius != activeRadius || !Mathf.Approximately(displayedStep, step);
            bool staticChanged = gridDirty || layoutChanged || displayedMask != mask;
            if (layoutChanged)
            {
                radius = activeRadius;
                displayedStep = step;
                grid.constraintCount = side;
                grid.cellSize = Vector2.one * step - grid.spacing;
                ((RectTransform)grid.transform).sizeDelta = Vector2.one * (step * side);
                portrait.rectTransform.sizeDelta = grid.cellSize - Vector2.one * 10;
                for (int i = 0; i < cells.Length; i++)
                    cells[i].root.SetActive(i < side * side);
            }
            if (staticChanged)
            {
                displayedMask = mask;
                gridDirty = false;
                if (size.gameObject.activeSelf) size.text = rig.Build.HasPermanentField
                    ? string.Format(Text("bunker.grid.count"), PermanentGridProgression.UnlockedCount(mask), 80)
                    : $"{side} × {side}";
                if (rig.Build.HasPermanentField)
                    for (int i = 0; i < side * side; i++)
                    {
                        var cell = new Vector2Int(i % side - radius, radius - i / side);
                        if (boardTiles[i] != null)
                            boardTiles[i].color = cell != Vector2Int.zero && !rig.Build.IsUnlockedCell(cell)
                                ? new Color32(27, 35, 44, 255) : new Color32(48, 65, 69, 255);
                    }
            }
            for (int i = 0; i < side * side; i++)
            {
                var cell = new Vector2Int(i % side - radius, radius - i / side);
                var socket = cells[i].available;
                bool free = legalTargets != null ? legalTargets.Contains(cell) && rig.Build.At(cell) == null : frontier.Contains(cell);
                if (socket.activeSelf != free) socket.SetActive(free);
            }
        }

        internal void Inspect(TelekineticBuild layout, TelekineticItem item, List<TelekineticItem> neighbours)
        {
            if (inspected == item && inspectedLayout == layout && inspectedAim == (item?.AimSteps ?? 0)) return;
            inspectedLayout = layout;
            inspected = item;
            inspectedAim = item?.AimSteps ?? 0;
            details.SetActive(item != null);
            if (item != null)
            {
                OrbitalRewardIconView.Set(icon, rig.GetItemIcon(item));
                itemName.text = TelekineticRig.ItemName(item, !rig.Build.HasPermanentField || rig.UsesQuality(item));
                itemName.color = rig.UsesQuality(item) ? TelekineticRig.QualityColor(item.Level) : itemNameBase;
                angle.text = !rig.UsesDirectedAim && item.IsWeapon && item.Kind != TelekineticPart.Saw
                    ? $"{Mathf.Repeat(item.Heading, 360):0.#}°" : "";
                effect.text = rig.DescribeItem(item, layout, out string improvement);
                bonus.text = improvement;
            }
            else bonus.text = string.Empty;
            linkCount.text = neighbours.Count.ToString();
            linkHint.gameObject.SetActive(neighbours.Count == 0);
            for (int i = 0; i < links.Length; i++)
            {
                var slot = links[i];
                bool visible = i < neighbours.Count;
                slot.icon.gameObject.SetActive(visible);
                slot.label.gameObject.SetActive(visible);
                if (!visible) continue;
                var neighbour = neighbours[i];
                OrbitalRewardIconView.Set(slot.icon, rig.GetItemIcon(neighbour));
                slot.label.text = TelekineticRig.ItemName(neighbour, !rig.Build.HasPermanentField);
            }
        }

        internal void Actions(bool auto, TelekineticItem selection, bool merging)
        {
            if (autoRotate != auto)
            {
                autoRotate = auto;
                rotationLabel.text = "F   " + Text(auto ? "constructor.autoOn" : "constructor.autoOff");
            }
            if (pairing != merging)
            {
                pairing = merging;
                mergeLabel.text = "M   " + Text(merging ? "constructor.pair" : "constructor.merge");
            }
            bool canMerge = rig.CanStartMerge(selection);
            bool directed = rig.DirectedWeaponMerge;
            bool showMerge = !directed && canMerge;
            if (merge.gameObject.activeSelf != showMerge) merge.gameObject.SetActive(showMerge);
            if (merge.interactable != canMerge) merge.interactable = canMerge;
            bool canStow = selection != null && !merging && rig.Build.IsInstalled(selection);
            if (stow.gameObject.activeSelf != canStow) stow.gameObject.SetActive(canStow);
        }

        internal void SetMergeModal(bool open)
        {
            var group = GetComponent<CanvasGroup>();
            if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            group.interactable = !open;
        }

        internal void Notice(string title, string delta = null, bool error = false)
        {
            Color color = error ? errorColor : hintColor;
            if (status.color != color) status.color = color;
            title ??= string.Empty;
            delta ??= string.Empty;
            if (status.text != title) status.text = title;
            if (changes.text != delta) changes.text = delta;
        }
    }
}
