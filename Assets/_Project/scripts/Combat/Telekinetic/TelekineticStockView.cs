using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Subject42.Combat.Telekinetic
{
    public sealed class TelekineticStockView : MonoBehaviour
    {
        [SerializeField] private TelekineticStockRow rowPrefab;
        [SerializeField] private RectTransform viewport, content, thumb;
        [SerializeField] private TextMeshProUGUI counter;
        [SerializeField] private GameObject empty;
        [SerializeField] private Image drop;
        [SerializeField] private float spacing = 6;
        [SerializeField] private Color valid = new Color32(121, 219, 202, 255);
        [SerializeField] private Color invalid = new Color32(255, 123, 108, 255);

        private readonly List<TelekineticStockRow> rows = new();
        private int count;
        private float Step => rowPrefab.Rect.rect.height + spacing;

        internal void Refresh(TelekineticRig rig, bool weapons)
        {
            var reserve = rig.Build.Reserve;
            int next = 0;
            for (int i = 0; i < reserve.Count; i++)
            {
                var item = reserve[i];
                if (item.IsWeapon != weapons) continue;
                if (next == rows.Count) rows.Add(Instantiate(rowPrefab, content, false));
                var row = rows[next];
                row.Rect.anchoredPosition = Vector2.down * (next * Step);
                row.Bind(rig, item);
                next++;
            }
            for (int i = next; i < count; i++) rows[i].Clear();
            count = next;
            counter.text = count.ToString();
            empty.SetActive(count == 0);
            content.sizeDelta = Vector2.up * Mathf.Max(0, count * Step - spacing);
            SetOffset(content.anchoredPosition.y);
        }

        internal void Present(TelekineticItem hovered, TelekineticItem held, TelekineticItem mergeSource,
            bool showDrop, bool canDrop, bool overDrop)
        {
            bool show = showDrop && (canDrop || overDrop);
            if (drop.gameObject.activeSelf != show) drop.gameObject.SetActive(show);
            if (show)
            {
                Color tint = canDrop ? valid : invalid;
                tint.a = overDrop ? 1f : .45f;
                drop.color = tint;
            }
            for (int i = 0; i < count; i++) rows[i].Present(hovered, held, mergeSource);
        }

        internal bool Contains(Vector2 mouse) =>
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, TelekineticRig.ScreenPoint(mouse));

        internal TelekineticItem At(Vector2 mouse)
        {
            Vector2 point = TelekineticRig.ScreenPoint(mouse);
            if (!RectTransformUtility.RectangleContainsScreenPoint(viewport, point) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(content, point, null, out var local))
                return null;

            int index = Mathf.FloorToInt(-local.y / Step);
            if (index < 0 || index >= count) return null;
            var row = rows[index];
            return row.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(row.Rect, point)
                ? row.Item : null;
        }

        internal void ShowLast() => SetOffset(content.rect.height);

        internal void Scroll(float delta) => SetOffset(content.anchoredPosition.y + delta * Step / 3f);

        private void OnRectTransformDimensionsChange()
        {
            if (count > 0) SetOffset(content.anchoredPosition.y);
        }

        private void SetOffset(float value)
        {
            float height = viewport.rect.height;
            float limit = Mathf.Max(0, content.rect.height - height);
            float offset = Mathf.Clamp(value, 0, limit);
            content.anchoredPosition = Vector2.up * offset;
            thumb.gameObject.SetActive(limit > 0);
            if (limit <= 0) return;
            float size = Mathf.Clamp(height * height / content.rect.height, 18, height);
            thumb.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size);
            thumb.anchoredPosition = Vector2.down * ((height - size) * offset / limit);
        }
    }
}
