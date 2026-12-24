using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Subject42UITheme;

/// <summary>One route site. Only selectable sites have a button and a selection frame.</summary>
public sealed class SurfaceRouteNode : MonoBehaviour
{
    [SerializeField] internal SurfaceMapPlate badge;
    [SerializeField] internal Image station;
    [SerializeField] internal SurfaceMapNodeFeedback preview;
    [SerializeField] internal Button button;
    [SerializeField] internal SurfaceMapPlate selection, face;
    [SerializeField] internal TMP_Text duration, difficulty;

    internal void Refresh(RouteNode node, bool selected)
    {
        chosen = selected;
        selection.gameObject.SetActive(selected);
        ApplyFocus();
        difficulty.color = SurfaceRouteCard.SignalFor(node.Difficulty);
        duration.color = PrimaryText;
        if (node.Expedition != null)
        {
            // Keep the new sector ID and travel time together on the existing badge.
            duration.enableAutoSizing = true;
            duration.fontSizeMin = 18f;
            duration.fontSizeMax = 23f;
            duration.textWrappingMode = TextWrappingModes.NoWrap;
            duration.text = node.Expedition.Id + "  " + SurfaceRouteCard.Duration(node);
        }
        else duration.text = SurfaceRouteCard.Duration(node);
        bool assignment = node.Expedition != null && MetaProgressionManager.Instance?.Missions?.ActiveAssignmentAt(node.Expedition.Id) != null;
        difficulty.text = (assignment ? "! " : string.Empty) + SurfaceRouteCard.Difficulty(node).ToUpperInvariant();
    }

    private Color idleFace, idleBadge;
    private bool hovered, chosen;

    private void ApplyFocus()
    {
        face.color = hovered ? new Color32(23, 57, 68, 255) : chosen ? new Color32(21, 43, 51, 255) : idleFace;
        badge.color = hovered ? Cyan : chosen ? SurfaceRoutePresentation.Signal : idleBadge;
    }

    internal void Bind(RouteNode node, Sprite artwork)
    {
        badge.name = $"Route location {node.SectorNumber}-{node.Row + 1}";
        if (station != null) station.sprite = artwork;
        if (button == null) return;
        idleBadge = badge.color;
        idleFace = face.color;
        // The visible border uses the same semantic focus color as ordinary actions.
        // Native Button still owns clicks; the existing node feedback handles pointing.
        button.transition = Selectable.Transition.None;
        if (preview != null)
        {
            preview.Available = true;
            preview.HoverChanged = over => { hovered = over; ApplyFocus(); };
        }
    }
}
