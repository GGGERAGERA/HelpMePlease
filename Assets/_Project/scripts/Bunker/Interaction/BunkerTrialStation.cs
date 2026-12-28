using UnityEngine;

[DisallowMultipleComponent]
public sealed class BunkerTrialStation : MonoBehaviour, IBunkerInteractable, IBunkerHoverable
{
    // Legacy scene binding. The physical entrance owns the range.
    [SerializeField] private SpriteRenderer plate;
    public bool CanInteract => false;
    public string InteractionText => string.Empty;
    public void Interact() { }
    public void SetHovered(bool hovered) { }
    private void Awake() { if (plate != null) plate.enabled = false; }

}
