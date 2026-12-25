using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public sealed class ExpeditionTaskChoice : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    [SerializeField] private Button button;
    [SerializeField] private TMP_Text title;
    [SerializeField] private TMP_Text description;
    [SerializeField] private TMP_Text reward;
    [SerializeField] private Graphic frame;
    [SerializeField] private GameObject selectedMark;
    private bool selected, hovered, focused;
    public Button Button => button;
    private void Awake() { if (button != null) button.transition = Selectable.Transition.None; }
    public void OnPointerEnter(PointerEventData _) { hovered = true; Paint(); }
    public void OnPointerExit(PointerEventData _) { hovered = false; Paint(); }
    public void OnSelect(BaseEventData _) { focused = true; Paint(); }
    public void OnDeselect(BaseEventData _) { focused = false; Paint(); }
    private void OnDisable() { hovered = focused = false; }
    private void Paint() => frame.color = (hovered || focused) && button.interactable ? Subject42UITheme.Cyan :
        selected ? new Color(.20f,.65f,.71f) : new Color(.13f,.37f,.42f);
    public void Present(ExpeditionTaskDefinition task, bool selected)
    {
        title.text = SurfaceMapBriefing.Text(task.Title);
        description.text = SurfaceMapBriefing.Format(task.Description, task.Target);
        reward.text = "+" + task.RewardCores;
        this.selected = selected; Paint();
        selectedMark.SetActive(selected);
    }
}
