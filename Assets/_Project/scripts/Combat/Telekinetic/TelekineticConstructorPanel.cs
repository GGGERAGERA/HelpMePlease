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
        private bool autoRotate, pairing;

        private void Awake()
        {
            close.onClick.AddListener(() => rig.SetEditing(false));
            rotate.onClick.AddListener(() => rig.AutoRotate = !rig.AutoRotate);
            stow.onClick.AddListener(() => rig.StowSelected());
            merge.onClick.AddListener(() => rig.ToggleMerge());
        }

        internal void Open(TelekineticRig owner, TelekineticPart? awarded)
        {
            rig = owner;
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

        internal void Refresh()
        {
            weapons.Refresh(rig, true);
            modules.Refresh(rig, false);
            inspectedLayout = null;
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

        internal void ShowGrid(int activeRadius, float step, HashSet<Vector2Int> frontier)
        {
            int side = activeRadius * 2 + 1;
            if (radius != activeRadius)
            {
                radius = activeRadius;
                size.text = $"{side} × {side}";
                grid.constraintCount = side;
                grid.cellSize = Vector2.one * step - grid.spacing;
                ((RectTransform)grid.transform).sizeDelta = Vector2.one * (step * side);
                portrait.rectTransform.sizeDelta = grid.cellSize - Vector2.one * 10;
                for (int i = 0; i < cells.Length; i++)
                    cells[i].root.SetActive(i < side * side);
            }
            for (int i = 0; i < side * side; i++)
            {
                var cell = new Vector2Int(i % side - radius, radius - i / side);
                var socket = cells[i].available;
                bool free = frontier.Contains(cell);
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
                OrbitalRewardIconView.Set(icon, rig.GetItemIcon(item.Kind));
                itemName.text = TelekineticRig.ItemName(item, true);
                angle.text = item.IsWeapon && item.Kind != TelekineticPart.Saw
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
                OrbitalRewardIconView.Set(slot.icon, rig.GetItemIcon(neighbour.Kind));
                slot.label.text = TelekineticRig.ItemName(neighbour, true);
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
            bool canMerge = selection != null && selection.CanMerge && selection.Level < 3;
            if (merge.gameObject.activeSelf != canMerge) merge.gameObject.SetActive(canMerge);
            bool canStow = selection != null && !merging;
            if (stow.gameObject.activeSelf != canStow) stow.gameObject.SetActive(canStow);
        }

        internal void Notice(string title, string delta = null, bool error = false)
        {
            status.color = error ? errorColor : hintColor;
            status.text = title ?? string.Empty;
            changes.text = delta ?? string.Empty;
        }
    }
}
