using UnityEngine;

// One continuous boundary, fitted to the actual authored circle. Old dashed sprites stay inactive.
public sealed class OrbitalRelayArenaVisual : MonoBehaviour
{
    [SerializeField] private OrbitalRelayEvent source;
    [SerializeField] private SpriteRenderer arenaBorder, spawnInner, spawnOuter;
    [SerializeField] private Color arenaTint = new(.69f, .45f, 1f, .65f);
    private const int Segments = 128;
    private Material boundaryMaterial;
    private LineRenderer line;
    private Vector2 lastCenter;
    private float lastRadius = -1f;
    public bool IsValid => source != null && arenaBorder != null && spawnInner != null && spawnOuter != null;

    public void Show(bool visible)
    {
        if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        if (!visible || source == null || source.ArenaBounds == null) return;
        if (line == null)
        {
            arenaBorder.enabled = spawnInner.enabled = spawnOuter.enabled = false;
            boundaryMaterial = AnomalyPowerVisuals.CreateMaterial("Relay continuous boundary");
            line = AnomalyPowerVisuals.CreateLine(transform, "Relay continuous boundary", arenaTint, .08f, Segments, boundaryMaterial);
            line.loop = true;
            line.numCapVertices = 0;
            line.sortingLayerID = arenaBorder.sortingLayerID;
            line.sortingOrder = arenaBorder.sortingOrder;
        }
        var bounds = source.ArenaBounds;
        Vector2 center = bounds.transform.TransformPoint(bounds.offset);
        float radius = source.ArenaRadius;
        if (lastCenter == center && Mathf.Approximately(lastRadius, radius)) return;
        lastCenter = center; lastRadius = radius;
        for (int i = 0; i < Segments; i++)
        {
            float angle = 2f * Mathf.PI * i / Segments;
            line.SetPosition(i, center + radius * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)));
        }
    }

    private void OnDestroy()
    {
        if (boundaryMaterial != null)
        {
            if (Application.isPlaying) Destroy(boundaryMaterial); else DestroyImmediate(boundaryMaterial);
        }
    }
}
