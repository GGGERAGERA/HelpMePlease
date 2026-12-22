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
    internal SurfaceMapGlyph symbol;
    [SerializeField] internal TMP_Text duration, difficulty;

    internal void Refresh(RouteNode node, bool selected)
    {
        selection.gameObject.SetActive(selected);
        if (station != null)
        {
            face.color = selected ? new Color32(43, 39, 34, 255) : idleFace;
            badge.color = selected ? SurfaceRoutePresentation.Signal : idleBadge;
            difficulty.color = SurfaceRouteCard.SignalFor(node.Difficulty);
            duration.color = PrimaryText;
        }
        else
        {
            face.color = selected ? SurfaceRoutePresentation.Signal : Surface;
            symbol.color = duration.color = difficulty.color = selected ? SurfaceRoutePresentation.Panel : PrimaryText;
        }
        duration.text = SurfaceRouteCard.Duration(node);
        difficulty.text = SurfaceRouteCard.Difficulty(node).ToUpperInvariant();
    }

    private Color idleFace, idleBadge;

    internal void Bind(RouteNode node, Sprite artwork)
    {
        badge.name = $"Route location {node.SectorNumber}-{node.Row + 1}";
        if (station != null) station.sprite = artwork;
        if (button == null) return;
        idleBadge = badge.color;
        idleFace = face.color;
    }
}
