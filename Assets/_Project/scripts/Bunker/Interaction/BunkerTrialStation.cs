using UnityEngine;

[DisallowMultipleComponent]
public sealed class BunkerTrialStation : MonoBehaviour, IBunkerInteractable, IBunkerHoverable
{
    [SerializeField] private SpriteRenderer plate;
    public bool CanInteract => isActiveAndEnabled && BunkerContext.Instance?.Panels != null && !SceneTransitionOverlay.IsTransitioning;
    public string InteractionText => LocalizationService.EnsureExists().Get("trial.title");
    public void Interact() { if (CanInteract) BunkerContext.Instance.Panels.OpenTrial(); }
    public void SetHovered(bool hovered) { if (plate != null) plate.color = hovered ? new Color(.65f, .95f, 1f) : Color.white; }
    private void OnDisable() => SetHovered(false);
}
