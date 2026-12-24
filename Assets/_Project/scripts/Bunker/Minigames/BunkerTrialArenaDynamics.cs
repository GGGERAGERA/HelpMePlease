using UnityEngine;

// Room-specific arrangement only. Actual zones and traps are the existing production actors.
public sealed class BunkerTrialArenaDynamics : MonoBehaviour
{
    private GameplayAreaService area;
    private LevelAnomalyController anomalies;
    private EnemySpawner enemies;
    private EnemyBomberMovement minePrefab;
    private Vector2 playerStart;
    private readonly LocalAnomalyZone[] zones = new LocalAnomalyZone[2];
    private Bounds bounds;
    private Vector2 zoneSize;
    private float elapsed;
    private bool minesPlaced;
    private Material boundaryMaterial;
    private readonly LineRenderer[] boundaries = new LineRenderer[2];

    internal void Configure(GameplayAreaService room, LevelAnomalyController controller, EnemySpawner spawner, EnemyBomberMovement mine, Vector2 start)
    { area = room; anomalies = controller; enemies = spawner; minePrefab = mine; playerStart = start; }

    internal void ApplyWave(LocalAnomalyData data, int wave)
    {
        if (area == null || anomalies == null || area.PlayableArea == null) return;
        ClearZones();
        anomalies.BeginSiteLayout();
        bounds = area.PlayableArea.bounds;
        zoneSize = new Vector2(Mathf.Min(8f, bounds.size.x * .35f), Mathf.Min(6f, bounds.size.y * .28f));
        elapsed = 0f;
        for (int i = 0; i < zones.Length; i++)
        {
            zones[i] = anomalies.SpawnSiteZone(data, Position(i), zoneSize, transform);
            if (zones[i] != null) AddExactBoundary(i, zones[i], data);
        }
        if (!minesPlaced)
        {
            minesPlaced = true;
            PlaceMines();
        }
    }

    private void AddExactBoundary(int index, LocalAnomalyZone zone, LocalAnomalyData data)
    {
        if (zone.FocusArea is not BoxCollider2D box) return;
        if (boundaryMaterial == null) boundaryMaterial = AnomalyPowerVisuals.CreateMaterial("Trial Zone Boundary");
        var line = AnomalyPowerVisuals.CreateLine(zone.transform, "Trial Zone Boundary", ProductionAnomalySite.TerritoryColor(data), .075f, 4, boundaryMaterial);
        line.useWorldSpace = false; line.loop = true; line.numCapVertices = 0;
        Vector2 half = box.size * .5f;
        line.SetPosition(0, box.offset + new Vector2(-half.x, -half.y));
        line.SetPosition(1, box.offset + new Vector2(half.x, -half.y));
        line.SetPosition(2, box.offset + new Vector2(half.x, half.y));
        line.SetPosition(3, box.offset + new Vector2(-half.x, half.y));
        anomalies.ConfigureZoneBoundaryRenderer(line);
        boundaries[index] = line;
    }

    private Vector2 Position(int lane)
    {
        float left = bounds.min.x + zoneSize.x * .5f + 1f;
        float right = bounds.max.x - zoneSize.x * .5f - 1f;
        float width = Mathf.Max(.01f, right - left);
        // A continuous, slow pass that reverses at the usable room edge, not at screen edges.
        float t = Mathf.PingPong(elapsed / width, 1f);
        if (lane == 1) t = 1f - t;
        float y = Mathf.Lerp(bounds.min.y, bounds.max.y, lane == 0 ? .32f : .70f);
        return new Vector2(Mathf.Lerp(left, right, t), y);
    }

    private void Update()
    {
        if (RunStateManager.Instance?.IsTrialRun != true || Time.deltaTime <= 0f) return;
        elapsed += Time.deltaTime;
        for (int i = 0; i < zones.Length; i++)
            if (zones[i] != null) zones[i].transform.position = Position(i);
    }

    private void PlaceMines()
    {
        if (minePrefab == null || enemies == null) return;
        // Distribute existing game obstacles across the interior while leaving the entry and start clear.
        Vector2[] points = { new(.20f,.22f), new(.72f,.22f), new(.38f,.37f), new(.17f,.58f), new(.81f,.56f), new(.41f,.75f), new(.70f,.83f) };
        foreach (var point in points)
        {
            Vector2 position = new(Mathf.Lerp(bounds.min.x,bounds.max.x,point.x), Mathf.Lerp(bounds.min.y,bounds.max.y,point.y));
            if ((position - playerStart).sqrMagnitude < 16f) continue;
            enemies.SpawnLocalTrialMine(minePrefab, position);
        }
    }

    private void ClearZones()
    {
        for (int i = 0; i < zones.Length; i++)
        {
            if (boundaries[i] != null) boundaries[i].enabled = false;
            boundaries[i] = null;
            if (zones[i] != null && anomalies != null) anomalies.CollapseSiteZone(zones[i]);
            zones[i] = null;
        }
    }
    private void OnDisable() => ClearZones();
    private void OnDestroy() { if (boundaryMaterial != null) Destroy(boundaryMaterial); }
}
