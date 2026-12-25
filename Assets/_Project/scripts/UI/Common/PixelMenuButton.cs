using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Authored equipment face; native Button owns input, navigation and interaction state.</summary>
public sealed class PixelMenuButton : Button
{
    [Header("Pixel presentation")]
    [SerializeField] private RectTransform face;
    [SerializeField] private TMP_Text label;
    [SerializeField] private bool ownsAudio = true;
    private Graphic runtimeLabel;
    [SerializeField] private Vector2 pressedOffset = new Vector2(0f, -3f);

    protected override void OnEnable()
    {
        // Existing action controls keep their native click handlers, navigation and layout.
        if (runtimeLabel == null)
        {
            runtimeLabel = label != null ? label : GetComponentInChildren<TMP_Text>(true);
            if (runtimeLabel == null) runtimeLabel = GetComponentInChildren<Text>(true);
        }
        if (runtimeLabel != null) runtimeLabel.color = Color.white;
        base.OnEnable();
    }

    protected override void DoStateTransition(SelectionState state, bool instant)
    {
        base.DoStateTransition(state, instant);
        if (face != null) face.anchoredPosition = state == SelectionState.Pressed ? pressedOffset : Vector2.zero;
        if (targetGraphic != null && transition != Transition.ColorTint)
        {
            Color faceTint = state switch
            {
                SelectionState.Pressed => new Color(.73f, .85f, .86f),
                SelectionState.Normal => new Color(.65f, .92f, 1f),
                _ => Color.white
            };
            targetGraphic.CrossFadeColor(faceTint, 0f, true, true);
        }
        if (runtimeLabel == null) return;
        Color tint = state switch
        {
            SelectionState.Highlighted or SelectionState.Selected or SelectionState.Pressed => Subject42UITheme.Background,
            SelectionState.Disabled => Subject42UITheme.SecondaryText,
            _ => Subject42UITheme.PrimaryText
        };
        runtimeLabel.CrossFadeColor(tint, 0f, true, true);
    }

    public override void OnPointerEnter(PointerEventData eventData)
    {
        base.OnPointerEnter(eventData);
        if (ownsAudio && IsActive() && IsInteractable()) AudioService.Instance?.Play(AudioCueId.UIHover);
    }

    public override void OnSelect(BaseEventData eventData)
    {
        base.OnSelect(eventData);
        if (ownsAudio && IsActive() && IsInteractable()) AudioService.Instance?.Play(AudioCueId.UIHover);
    }

    public override void OnPointerClick(PointerEventData eventData)
    {
        if (ownsAudio && eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable())
            AudioService.Instance?.Play(AudioCueId.UIConfirm);
        base.OnPointerClick(eventData);
    }

    public override void OnSubmit(BaseEventData eventData)
    {
        if (ownsAudio && IsActive() && IsInteractable()) AudioService.Instance?.Play(AudioCueId.UIConfirm);
        base.OnSubmit(eventData);
    }
}
