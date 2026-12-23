using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class PermanentGridBunkerPanel : MonoBehaviour
{
    // Provisional balance knob; the final cost is not part of the mechanic.
    [SerializeField, Min(1)] private int cellGoldCost = 50;
    [SerializeField] private GridLayoutGroup grid;
    [SerializeField] private Button[] cells;
    [SerializeField] private TextMeshProUGUI[] cellLabels;
    [SerializeField] private Button purchase;
    [SerializeField] private TextMeshProUGUI title, count, status, buyLabel, legend;
    private Vector2Int? selected;

    private void Awake()
    {
        for (int i = 0; i < cells.Length; i++)
        {
            var colors = cells[i].colors; colors.disabledColor = Color.white; cells[i].colors = colors;
            int captured = i;
            cells[i].onClick.AddListener(() => Select(CellAt(captured)));
        }
        purchase.onClick.AddListener(Buy);
    }

    private Vector2Int CellAt(int index) =>
        new(index % PermanentGridProgression.Side - PermanentGridProgression.MaxRadius,
            PermanentGridProgression.MaxRadius - index / PermanentGridProgression.Side);

    public void Show()
    {
        gameObject.SetActive(true);
        ResizeGrid();
        Refresh();
    }

    public void Hide() => gameObject.SetActive(false);
    private void OnDisable() => selected = null;
    private void OnRectTransformDimensionsChange() => ResizeGrid();
    private void LateUpdate() => ResizeGrid();
    private void ResizeGrid()
    {
        if (grid == null) return;
        var rect = (RectTransform)grid.transform;
        var side = Mathf.Min(rect.rect.width, rect.rect.height);
        float spacing = grid.spacing.x;
        float step = Mathf.Max(1f, (side - spacing * (PermanentGridProgression.Side - 1)) / PermanentGridProgression.Side);
        if (!Mathf.Approximately(grid.cellSize.x, step)) grid.cellSize = Vector2.one * step;
    }
    private void Select(Vector2Int cell)
    {
        if (!PermanentGridProgression.CanUnlock(PermanentGridProgression.ReadMask(), cell)) return;
        selected = cell;
        Refresh();
    }
    private void Buy()
    {
        if (selected is not Vector2Int cell) return;
        bool purchased = PermanentGridProgression.TryPurchase(CurrencyManager.Instance, cell, cellGoldCost);
        AudioService.Instance?.Play(purchased ? AudioCueId.Purchase : AudioCueId.PurchaseFail);
        if (purchased) selected = null;
        Refresh();
    }
    public void Refresh()
    {
        string mask = PermanentGridProgression.ReadMask();
        var wallet = CurrencyManager.Instance;
        var l = LocalizationService.Instance;
        title.text = l.Get("bunker.grid.title");
        count.text = string.Format(l.Get("bunker.grid.count"), PermanentGridProgression.UnlockedCount(mask), 80);
        legend.text = l.Get("bunker.grid.legend");
        for (int i = 0; i < cells.Length; i++)
        {
            Vector2Int cell = CellAt(i);
            bool core = cell == Vector2Int.zero;
            bool owned = PermanentGridProgression.IsUnlocked(mask, cell);
            bool adjacent = PermanentGridProgression.CanUnlock(mask, cell);
            bool focus = selected == cell && adjacent;
            cells[i].interactable = adjacent;
            ((Image)cells[i].targetGraphic).color = core ? StationPixelVisuals.Gold :
                focus ? StationPixelVisuals.Gold : owned ? StationPixelVisuals.CyanMuted :
                adjacent ? StationPixelVisuals.PanelRaised : StationPixelVisuals.Window;
            cellLabels[i].text = core ? "42" : adjacent ? "+" : "";
            cellLabels[i].color = core || focus ? StationPixelVisuals.Window :
                owned ? StationPixelVisuals.Text : StationPixelVisuals.Cyan;
        }
        bool chosen = selected is Vector2Int p && PermanentGridProgression.CanUnlock(mask, p);
        status.text = chosen ? string.Format(l.Get("bunker.grid.selected"), selected.Value.x, selected.Value.y, wallet?.TotalGold ?? 0)
            : l.Get("bunker.grid.choose");
        buyLabel.text = string.Format(l.Get("bunker.grid.buy"), cellGoldCost);
        purchase.interactable = chosen && wallet != null && wallet.TotalGold >= cellGoldCost;
    }
}
