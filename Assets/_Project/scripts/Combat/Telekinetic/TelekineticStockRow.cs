using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Subject42.Combat.Telekinetic
{
    public sealed class TelekineticStockRow : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TextMeshProUGUI label;
        [SerializeField] private RectTransform[] cells;
        [SerializeField] private GameObject hover, merge;

        private TelekineticRig owner;
        private Color labelBase;
        private void Awake() => labelBase = label.color;
        internal TelekineticItem Item { get; private set; }
        internal RectTransform Rect => (RectTransform)transform;

        internal void Bind(TelekineticRig rig, TelekineticItem item)
        {
            owner = rig;
            Item = item;
            OrbitalRewardIconView.Set(icon, rig.GetItemIcon(item));
            label.text = TelekineticRig.ItemName(item, !rig.Build.HasPermanentField || rig.UsesWeaponQuality(item));
            label.color = rig.UsesWeaponQuality(item) ? TelekineticRig.QualityColor(item.Level) : labelBase;

            // Use the rotated footprint, including parts stored after a swap.
            var min = item.Cell(0);
            var max = min;
            for (int i = 1; i < item.CellCount; i++)
            {
                var cell = item.Cell(i);
                min = Vector2Int.Min(min, cell);
                max = Vector2Int.Max(max, cell);
            }
            Vector2 center = (Vector2)(min + max) * 0.5f;
            float step = cells[0].sizeDelta.x + 2;
            for (int i = 0; i < cells.Length; i++)
            {
                bool used = i < item.CellCount;
                cells[i].gameObject.SetActive(used);
                if (used) cells[i].anchoredPosition = ((Vector2)item.Cell(i) - center) * step;
            }
            Present(null, null, null);
        }

        internal void Present(TelekineticItem hovered, TelekineticItem held, TelekineticItem mergeSource)
        {
            bool show = Item != held;
            if (gameObject.activeSelf != show) gameObject.SetActive(show);
            if (!show) return;

            bool hot = held == null && Item == hovered;
            bool pair = owner != null && (owner.DirectedWeaponMerge ? owner.IsMergeTarget(Item, mergeSource) : owner.IsMergeTarget(mergeSource, Item));
            if (hover.activeSelf != hot) hover.SetActive(hot);
            if (merge.activeSelf != pair) merge.SetActive(pair);
        }

        internal void Clear()
        {
            Item = null;
            gameObject.SetActive(false);
        }
    }
}
