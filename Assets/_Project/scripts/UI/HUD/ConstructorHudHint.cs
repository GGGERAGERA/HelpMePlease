using Subject42.Combat.OrbitalStation;
using UnityEngine;
using UnityEngine.UI;

// Authored beside the other HUD counters; the existing cursor Canvas draws above it.
public sealed class ConstructorHudHint : MonoBehaviour
{
    [SerializeField] private HUDManager hud;
    [SerializeField] private CanvasGroup visibility;
    [SerializeField] private Button button;
    private OrbitalStationRuntime station;
    private Color normalColor;
    private TMPro.TMP_Text label;
    private Color normalLabelColor;
    private bool attention;

    private void Awake()
    {
        normalColor = button.targetGraphic.color;
        label = button.GetComponentInChildren<TMPro.TMP_Text>();
        if (label != null) normalLabelColor = label.color;
    }

    public void Bind(GameObject player)
    {
        station=player!=null ? player.GetComponentInChildren<OrbitalStationRuntime>() : null;
        Refresh();
    }

    private void LateUpdate() => Refresh();

    private void Refresh()
    {
        bool visible=station!=null && station.IsInitialized && station.UsesTelekineticRig && hud.IsInformationVisible;
        visibility.alpha=visible?1f:0f;
        visibility.blocksRaycasts=visible;
        visibility.interactable=visible;
        button.interactable=visible && station.InputOwner.CanOpenConstructor;
        bool pulse = button.interactable && station.State.Telekinetic.HasUnreviewedReservePart;
        if (pulse)
        {
            button.targetGraphic.color = Color.Lerp(new Color32(36, 155, 163, 255),
                new Color32(86, 255, 247, 255), Mathf.PingPong(Time.unscaledTime * 2f, 1f));
            if (label != null) label.color = new Color32(10, 28, 33, 255);
        }
        else if (attention)
        {
            button.targetGraphic.color = normalColor;
            if (label != null) label.color = normalLabelColor;
        }
        attention = pulse;
    }

    public void Open()
    {
        if (station!=null) station.InputOwner.TryToggleConstructor();
    }
}
