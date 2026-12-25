using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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
    private int hovered = -1;
    private string mask;
    private bool[] frontier;
    private int opened, gold;
    private static readonly Color Closed = new(.035f, .055f, .075f, 1f);
    private static readonly Color Board = new(.065f, .095f, .13f, 1f);
    private static readonly Color Available = new(.075f, .18f, .22f, 1f);
    private static readonly Color Unaffordable = new(.21f, .16f, .095f, 1f);

    private void Awake()
    {
        frontier = new bool[cells.Length];
        // Opaque board isolates the new grid from the old decorative orbit underneath.
        var back = grid.GetComponent<Image>() ?? grid.gameObject.AddComponent<Image>();
        back.color = Board;
        back.raycastTarget = false;
        for (int i = 0; i < cells.Length; i++)
        {
            var colors = cells[i].colors;
            colors.normalColor = colors.disabledColor = colors.highlightedColor = colors.selectedColor = Color.white;
            cells[i].colors = colors;
            int captured = i;
            cells[i].onClick.AddListener(() => Select(CellAt(captured)));
            var trigger = cells[i].GetComponent<EventTrigger>() ?? cells[i].gameObject.AddComponent<EventTrigger>();
            AddHover(trigger, EventTriggerType.PointerEnter, () => Hover(captured));
            AddHover(trigger, EventTriggerType.PointerExit, () => { if (hovered == captured) Hover(-1); });
        }
        purchase.onClick.AddListener(Buy);
    }

    private static void AddHover(EventTrigger trigger, EventTriggerType type, System.Action action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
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
    private void OnDisable() { selected = null; hovered = -1; }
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

    private void Hover(int index)
    {
        if (frontier == null || mask == null) return;
        int previous = hovered;
        hovered = index >= 0 && frontier[index] ? index : -1;
        if (hovered == previous) return;
        if (previous >= 0) PaintCell(previous);
        if (hovered >= 0) PaintCell(hovered);
        RefreshStatus();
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
        if (purchased) { selected = null; hovered = -1; }
        Refresh();
    }

    public void Refresh()
    {
        mask = PermanentGridProgression.ReadMask();
        opened = PermanentGridProgression.UnlockedCount(mask);
        gold = CurrencyManager.Instance?.TotalGold ?? 0;
        var l = LocalizationService.Instance;
        title.text = l.Get("bunker.grid.title");
        count.text = string.Format(l.Get("bunker.grid.count"), opened, 80);
        legend.text = l.Get("bunker.grid.legend");
        if (selected is Vector2Int p && !PermanentGridProgression.CanUnlockValidatedMask(mask, p)) selected = null;
        for (int i = 0; i < cells.Length; i++)
        {
            frontier[i] = PermanentGridProgression.CanUnlockValidatedMask(mask, CellAt(i));
            cells[i].interactable = frontier[i];
        }
        if (hovered >= 0 && !frontier[hovered]) hovered = -1;
        for (int i = 0; i < cells.Length; i++) PaintCell(i);
        RefreshStatus();
    }

    private void PaintCell(int index)
    {
        Vector2Int cell = CellAt(index);
        bool core = cell == Vector2Int.zero;
        bool owned = PermanentGridProgression.IsUnlocked(mask, cell);
        bool available = frontier[index];
        bool chosen = selected == cell && available;
        bool over = hovered == index && available;
        bool affordable = gold >= cellGoldCost;
        cells[index].targetGraphic.color = core || chosen ? StationPixelVisuals.Gold :
            over ? (affordable ? StationPixelVisuals.Cyan : new Color(.8f, .52f, .23f, 1f)) :
            owned ? StationPixelVisuals.CyanMuted : available ? (affordable ? Available : Unaffordable) : Closed;
        cellLabels[index].text = core ? "42" : available ? "+" : "";
        cellLabels[index].color = core || chosen || over ? StationPixelVisuals.Window :
            affordable ? StationPixelVisuals.Cyan : StationPixelVisuals.Gold;
    }

    private void RefreshStatus()
    {
        var l = LocalizationService.Instance;
        bool chosen = selected.HasValue;
        bool preview = chosen || hovered >= 0;
        bool affordable = CurrencyManager.Instance != null && gold >= cellGoldCost;
        status.text = !preview ? l.Get("bunker.grid.choose") :
            affordable ? string.Format(l.Get("bunker.grid.selected"), opened + 1, gold, gold - cellGoldCost) :
            string.Format(l.Get("bunker.grid.unaffordable"), cellGoldCost - gold, opened);
        buyLabel.text = string.Format(l.Get("bunker.grid.buy"), cellGoldCost);
        purchase.interactable = chosen && affordable;
        if (purchase is PixelMenuButton)
        {
            // The common button handles visual states; only eligibility belongs here.
            purchase.targetGraphic.color = Color.white;
            buyLabel.color = Color.white;
            return;
        }
        purchase.targetGraphic.color = purchase.interactable ? StationPixelVisuals.Gold : StationPixelVisuals.PanelRaised;
        buyLabel.color = purchase.interactable ? StationPixelVisuals.Window : StationPixelVisuals.Text;
    }
}
