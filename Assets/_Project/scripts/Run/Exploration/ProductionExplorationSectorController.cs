using Random = GameplayRandom.WorldRandom;
using System.Collections.Generic;
using UnityEngine;

public sealed class ProductionExplorationSectorController : MonoBehaviour
{
    private const int NormalSiteCount = 6;
    private const int TotalSiteCount = NormalSiteCount + 1;
    private const int LayoutAttempts = 200;
    private const int CoverageGridSize = 30;
    private const int SpecialLineSamples = 20;


    private const int BreakableOverlapBufferSize = 16;

    internal readonly struct SiteRegion
    {
        public Vector2 Center { get; }
        public Vector2 Size { get; }
        public Rect Bounds => new(Center - Size * 0.5f, Size);

        public SiteRegion(Vector2 center, Vector2 size)
        {
            Center = center;
            Size = size;
        }
    }

    private readonly struct LayoutDiagnostics
    {
        public int Attempts { get; }
        public float Coverage { get; }
        public float SpecialDistance { get; }
        public float MaximumTravelDistance { get; }
        public float NormalLineShare { get; }
        public string ExitMembership { get; }
        public bool UsedFallback { get; }

        public LayoutDiagnostics(
            int attempts,
            float coverage,
            float specialDistance,
            float maximumTravelDistance,
            float normalLineShare,
            string exitMembership,
            bool usedFallback)
        {
            Attempts = attempts;
            Coverage = coverage;
            SpecialDistance = specialDistance;
            MaximumTravelDistance = maximumTravelDistance;
            NormalLineShare = normalLineShare;
            ExitMembership = exitMembership;
            UsedFallback = usedFallback;
        }
    }

    [Tooltip("Optional scene artwork for the existing territory mesh, including special sites.")]
    [SerializeField] private Material territoryArtwork;
    private ProductionSectorProps propScatter;
    public int PropSeed => propScatter != null ? propScatter.Seed : 0;
    public int PropCount => propScatter != null ? propScatter.Count : 0;
    public void RegenerateProps() => propScatter?.Regenerate();
    public void ClearProps() => propScatter?.Clear();
    public void ChangePropSeed(int delta) => propScatter?.ChangeSeed(delta);

    private ExplorationSectorConfig config;
    public ExplorationSectorConfig Config => config;
    private GameplayAreaService gameplayArea;
    private EnemySpawner enemySpawner;
    private WorldEventSpawner eventSpawner;
    private LevelAnomalyController anomalyController;
    private RunFlowController runFlow;
    private Vector2[] breakableNormalSitePositions;
    private Vector2 breakableSpecialSitePosition;
    private Vector2 breakableExitPosition;
    private bool hasBreakableLayout;
    private Vector2? layoutSpawnPosition;
    private readonly HashSet<WorldEvent> layoutIgnoredEvents = new();
    private readonly List<WorldBreakable> spawnedBreakables = new();
    private readonly List<ResourceNode> resourceNodes = new();
    private readonly List<WorldLootChest> ownedRewardChests = new();
    private readonly List<ProductionAnomalySite> ownedSites = new();
    private ProductionSectorExit sectorExit;
    private OrbitalRelayEvent tutorialRelay;
    private readonly Collider2D[] breakableOverlapBuffer =
        new Collider2D[BreakableOverlapBufferSize];

    public static ProductionExplorationSectorController ActiveInstance
        { get; private set; }

    private void OnEnable()
    {
        ActiveInstance = this;
    }

    private void OnDisable()
    {
        RunStateManager.Instance?.UnregisterSceneCleanup(ReleaseRunScene);
        ReleaseRunScene();
        if (ActiveInstance == this)
            ActiveInstance = null;
    }

    private void OnDestroy() => ReleaseRunScene();

    private void ReleaseRunScene()
    {
        if (Exchange != null)
        {
            Exchange.gameObject.SetActive(false);
            Destroy(Exchange.gameObject);
            Exchange = null;
        }
        ClearOwnedSites();
        if (tutorialRelay != null)
        {
            tutorialRelay.DisposeForOwnerReset();
            tutorialRelay = null;
        }
        if (sectorExit != null)
        {
            sectorExit.gameObject.SetActive(false);
            Destroy(sectorExit.gameObject);
            sectorExit = null;
        }
        ClearResourceNodes();
        ClearOwnedRewardChests();
        ClearSpawnedBreakables();
        propScatter?.Clear();
        propScatter = null;
        if (PortalPair != null)
        {
            PortalPair.gameObject.SetActive(false);
            Destroy(PortalPair.gameObject);
            PortalPair = null;
        }
        hasBreakableLayout = false;
        tutorialRelayPrefab = null;
        breakableNormalSitePositions = null;
        layoutIgnoredEvents.Clear();
    }

    private void ClearOwnedSites()
    {
        foreach (var site in ownedSites)
            if (site != null) site.DisposeSite();
        ownedSites.Clear();
    }

    private void ClearOwnedRewardChests()
    {
        foreach (var chest in ownedRewardChests)
            if (chest != null) { chest.gameObject.SetActive(false); Destroy(chest.gameObject); }
        ownedRewardChests.Clear();
    }

    private void ReleaseTutorialEventRoot(WorldEvent worldEvent)
    {
        if (tutorialRelay == worldEvent) tutorialRelay = null;
        if (worldEvent == null) return;
        worldEvent.gameObject.SetActive(false);
        Destroy(worldEvent.gameObject);
    }

    private ProductionAnomalySite CreateSite(string siteName)
    {
        var siteObject = new GameObject(siteName);
        siteObject.transform.SetParent(transform, false);
        var site = siteObject.AddComponent<ProductionAnomalySite>();
        site.TerritoryArtwork = territoryArtwork;
        ownedSites.Add(site);
        return site;
    }

    public bool Initialize(
        ExplorationSectorConfig explorationConfig,
        GameplayAreaService area,
        EnemySpawner enemies,
        WorldEventSpawner events,
        LevelAnomalyController anomalies,
        RunFlowController flow)
    {
        ReleaseRunScene();
        RunThreatController threatController =
            gameObject.GetComponent<RunThreatController>();

        if (threatController == null)
        {
            Debug.LogError("[ExplorationSector] Authored RunThreatController is missing.", this);
            enabled = false;
            return false;
        }


        config = explorationConfig;
        gameplayArea = area;
        enemySpawner = enemies;
        eventSpawner = events;
        anomalyController = anomalies;
        runFlow = flow;
        layoutSpawnPosition = null;

        if (!ValidateDependencies())
            return false;

        RunStateManager.EnsureExists().RegisterSceneCleanup(ReleaseRunScene);

        anomalyController.BeginSiteLayout();
        if (TutorialController.IsTutorialSector)
            return InitializeTutorialSector();
        eventSpawner.ConfigureSiteControlledMode(TotalSiteCount);

        if (!BuildLayout(
                out Vector2[] normalPositions,
                out Vector2[] normalSizes,
                out Vector2 specialPosition,
                out Vector2 specialSize,
                out Vector2 exitPosition,
                out LayoutDiagnostics layoutDiagnostics))
        {
            return false;
        }

        List<WorldEvent> siteEvents = BuildSiteEventPool(normalSizes);

        if (siteEvents.Count == 0)
        {
            Debug.LogError(
                "[ExplorationSector] No Hold/Corridor/False Signal " +
                "event prefabs are available."
            );
            return false;
        }

        LocalAnomalyData[] normalAnomalies = BuildNormalAnomalyPool();
        eventSpawner.ReserveSectorExit(exitPosition, config.ExitRadius);
        if (!TryAssignSiteEvents(siteEvents, normalPositions, normalSizes,
                specialPosition, specialSize, out siteEvents, out string admissionError))
        {
            ReleaseRunScene();
            Debug.LogError($"[ExplorationSector] Site event assignment rejected: exit={exitPosition:F5} radius={config.ExitRadius:F5}; " + admissionError, this);
            return false;
        }

        for (int i = 0; i < NormalSiteCount; i++)
        {
            ProductionAnomalySite site = CreateSite($"Normal Anomaly Site {i + 1}");
            if (!site.InitializeNormal(
                normalPositions[i],
                normalSizes[i],
                normalAnomalies[i % normalAnomalies.Length],
                siteEvents[i % siteEvents.Count],
                eventSpawner,
                anomalyController,
                exitPosition,
                config.ExitRadius,
                config.AnomalyTerritoryFill
            ))
            {
                ReleaseRunScene();
                Debug.LogError("[ExplorationSector] Required site objective could not be admitted; sector initialization rejected.");
                return false;
            }
        }

        AnomalyPowerType specialPower = SelectSpecialPower();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        LogLayoutDiagnostics(
            layoutDiagnostics,
            specialPower,
            normalPositions,
            normalSizes,
            specialPosition,
            specialSize,
            exitPosition
        );
#endif
        ProductionAnomalySite specialSite = CreateSite($"Special Anomaly Site - {specialPower}");
        if (!specialSite.InitializeSpecial(
                specialPosition,
                specialSize,
                specialPower,
                siteEvents[NormalSiteCount % siteEvents.Count],
                eventSpawner,
                anomalyController,
                gameObject,
                config,
                exitPosition,
                config.ExitRadius))
        {
            ReleaseRunScene();
            return false;
        }

        GameObject exitObject = new("Sector Exit");
        exitObject.transform.SetParent(transform, false);
        sectorExit =
            exitObject.AddComponent<ProductionSectorExit>();
        sectorExit.Initialize(exitPosition, config.ExitRadius, runFlow, config.SectorExitGlow);

        breakableNormalSitePositions = normalPositions;
        breakableSpecialSitePosition = specialPosition;
        breakableExitPosition = exitPosition;
        hasBreakableLayout = true;

        int breakableCount = SpawnWorldBreakables(
            normalPositions,
            specialPosition,
            exitPosition
        );
        SpawnProductionRewardChest(
            normalPositions,
            specialPosition,
            exitPosition);

        SpawnResourceNodes();
        // Place decoration after gameplay objects so its profile/seed never drives their placement.
        propScatter = new ProductionSectorProps(transform, gameplayArea, normalPositions,
            specialPosition, exitPosition, config.ExitRadius, config.PropScatterProfile);
        propScatter.Regenerate();

        SpawnPortalPair();
        PlaceExchange();
        threatController.Initialize(config.ThreatConfig, enemySpawner);

        Debug.Log(
            $"[ExplorationSector] Sector ready: {NormalSiteCount} Normal, " +
            $"1 Special ({specialPower}), {layoutDiagnostics.Coverage:P0} " +
            $"map coverage, {breakableCount} breakables, " +
            $"Exit at {exitPosition}."
        );
        return true;
    }

    internal FieldExchange Exchange { get; private set; }

    private void PlaceExchange()
    {
        var run = RunStateManager.Instance;
        if (run == null || run.ExchangeUsed || run.ExchangeSector == 0 || run.ExchangeSector != run.CurrentLevel) return;
        var player = PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true);
        if (!player) return;
        var rng = new System.Random(GameplayRandom.IsActive ? GameplayRandom.Seed : System.Guid.NewGuid().GetHashCode());
        var occupied = new List<Vector2>();
        foreach (var node in resourceNodes) if (node) occupied.Add(node.transform.position);
        foreach (var chest in ownedRewardChests) if (chest) occupied.Add(chest.transform.position);
        foreach (var obstacle in spawnedBreakables) if (obstacle) occupied.Add(obstacle.transform.position);
        if (PortalPair) { occupied.Add(PortalPair.PositionA); occupied.Add(PortalPair.PositionB); }
        Physics2D.SyncTransforms();
        var filter = new ContactFilter2D { useTriggers = false };
        for (int i = 0; i < 128; i++)
        {
            float angle = (float)rng.NextDouble() * 2f * Mathf.PI;
            float radius = Mathf.Lerp(6f, 13f, (float)rng.NextDouble());
            Vector2 point = (Vector2)player.position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            if (!IsBreakablePositionValid(point, player.position, breakableNormalSitePositions,
                breakableSpecialSitePosition, breakableExitPosition, occupied, 5f, 1f) ||
                Physics2D.OverlapCircle(point, 1.2f, filter, breakableOverlapBuffer) != 0 ||
                occupied.Exists(p => (point - p).sqrMagnitude < 9f)) continue;
            bool tooClose = false;
            foreach (var site in eventSpawner.SpawnedEvents)
                if (site && Vector2.Distance(point, site.transform.position) < 4f) { tooClose = true; break; }
            if (tooClose) continue;
            var root = new GameObject("Field Exchange");
            root.transform.SetParent(transform, false);
            root.transform.position = point;
            Exchange = root.AddComponent<FieldExchange>();
            Exchange.Initialize(run, player);
            return;
        }
        Debug.LogWarning("[FieldExchange] No safe position near the entrance.", this);
    }

    public ProductionPortalPair PortalPair { get; private set; }
    private OrbitalRelayEvent tutorialRelayPrefab;
    private Vector2 tutorialRelayPosition;
    private Vector2 tutorialRelaySize;

    public bool TryRespawnTutorialRelay(out OrbitalRelayEvent relay)
    {
        relay = null;
        if (!TutorialController.IsTutorialSector || tutorialRelayPrefab == null || eventSpawner == null) return false;
        if (!eventSpawner.SpawnSiteEventAt(tutorialRelayPrefab, tutorialRelayPosition, tutorialRelayPosition,
                tutorialRelaySize, true, out WorldEvent target, transform, ReleaseTutorialEventRoot)) return false;
        relay = target as OrbitalRelayEvent;
        tutorialRelay = relay;
        return relay != null;
    }

    private bool InitializeTutorialSector()
    {
        // Reuse the production relay and exit, without random sites, anomalies,
        // breakables, resources, portals or the normal pressure director.
        eventSpawner.ConfigureSiteControlledMode(1);
        OrbitalRelayEvent capture = null;
        foreach (var prefab in eventSpawner.EventPrefabs)
            if (prefab is OrbitalRelayEvent zone && eventSpawner.IsEventPrefabEnabled(zone))
            { capture = zone; break; }
        var player = PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true);
        if (capture == null || player == null || TutorialController.Active == null)
        {
            Debug.LogError("[Tutorial] Relay event or player is missing.", this);
            return false;
        }

        Vector2 origin = player.position;
        float captureRadius = Mathf.Max(3f, eventSpawner.GetSiteEventFootprintRadius(capture));
        Vector2 captureSize = Vector2.one * captureRadius * 2f;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * Mathf.PI / 4f;
            Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
            Vector2 eventPosition = origin + direction * (captureRadius + 7f);
            Vector2 exitPosition = eventPosition + direction * (captureRadius + config.ExitRadius + 3f);
            if (!IsFootprintClear(eventPosition, captureSize) ||
                !IsFootprintClear(exitPosition, Vector2.one * config.ExitRadius * 2f)) continue;
            if (!eventSpawner.SpawnSiteEventAt(capture, eventPosition, eventPosition,
                    captureSize, true, out WorldEvent target, transform, ReleaseTutorialEventRoot)) return false;
            tutorialRelayPrefab = capture; tutorialRelayPosition = eventPosition; tutorialRelaySize = captureSize;
            tutorialRelay = (OrbitalRelayEvent)target;
            TutorialController.Active.ConfigureTarget((OrbitalRelayEvent)target);
            var exit = new GameObject("Tutorial Sector Exit").AddComponent<ProductionSectorExit>();
            exit.transform.SetParent(transform, false);
            sectorExit = exit;
            exit.Initialize(exitPosition, config.ExitRadius, runFlow, config.SectorExitGlow);
            return true;
        }
        Debug.LogError("[Tutorial] No clear space for the relay and exit.", this);
        return false;
    }

    public bool SpawnPortalPair()
    {
        if (!hasBreakableLayout) return false;
        Physics2D.SyncTransforms();
        Bounds bounds = gameplayArea.PlayableArea.bounds;
        var candidates = new List<Vector2>();
        for (int i = 0; i < 1500; i++)
        {
            Vector2 point = new(Random.Range(bounds.min.x, bounds.max.x), Random.Range(bounds.min.y, bounds.max.y));
            if (!IsFootprintClear(point, Vector2.one * 3f) ||
                Vector2.Distance(point, breakableExitPosition) < config.ExitRadius + 2f) continue;
            // Territories tile the map; portals may occupy them. Physical clearance still applies above.
            foreach (Vector2 other in candidates)
            {
                if (Vector2.Distance(point, other) < Mathf.Max(12f, bounds.size.magnitude * 0.4f)) continue;
                if (PortalPair != null) { PortalPair.gameObject.SetActive(false); Destroy(PortalPair.gameObject); }
                var root = new GameObject("Sector Portal Pair");
                root.transform.SetParent(transform, false);
                PortalPair = root.AddComponent<ProductionPortalPair>();
                PortalPair.Initialize(other, point, config.PortalVisualPrefab);
                return true;
            }
            candidates.Add(point);
        }
        Debug.LogWarning("[ExplorationSector] No safe distant portal pair found.");
        return false;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool RegenerateAnomalyLayout()
    {
        if (!hasBreakableLayout) return false;
        var previousSites = new List<ProductionAnomalySite>(ownedSites);
        foreach (var site in previousSites)
            if (site != null && site.SiteEvent != null) layoutIgnoredEvents.Add(site.SiteEvent);
        bool built;
        Vector2[] positions, sizes;
        Vector2 specialPosition, specialSize, exit;
        try
        {
            built = BuildLayout(out positions, out sizes, out specialPosition,
                out specialSize, out exit, out _);
        }
        finally { layoutIgnoredEvents.Clear(); }
        if (!built) return false;
        ClearOwnedSites();
        anomalyController.BeginSiteLayout();
        eventSpawner.ConfigureSiteControlledMode(TotalSiteCount);
        var events = BuildSiteEventPool(sizes);
        eventSpawner.ReserveSectorExit(exit, config.ExitRadius);
        if (!TryAssignSiteEvents(events, positions, sizes, specialPosition, specialSize,
                out events, out string admissionError))
        {
            Debug.LogError($"[ExplorationSector] Site event assignment rejected: exit={exit:F5} radius={config.ExitRadius:F5}; " + admissionError, this);
            return false;
        }
        var anomalies = BuildNormalAnomalyPool();
        for (int i = 0; i < NormalSiteCount; i++)
            CreateSite($"Normal Anomaly Site {i + 1}")
                .InitializeNormal(positions[i], sizes[i], anomalies[i % anomalies.Length],
                    events[i % events.Count], eventSpawner, anomalyController, exit, config.ExitRadius,
                    config.AnomalyTerritoryFill);
        bool special = CreateSite("Special Anomaly Site")
            .InitializeSpecial(specialPosition, specialSize, SelectSpecialPower(),
                events[NormalSiteCount % events.Count], eventSpawner, anomalyController,
                gameObject, config, exit, config.ExitRadius);
        breakableNormalSitePositions = positions;
        breakableSpecialSitePosition = specialPosition;
        SpawnPortalPair();
        return special;
    }
#endif

    public void ClearResourceNodes()
    {
        foreach (var node in resourceNodes)
        {
            if (node == null) continue;
            node.gameObject.SetActive(false);
            Destroy(node.gameObject);
        }
        resourceNodes.Clear();
    }

    public int SpawnResourceNodes()
    {
        if (!hasBreakableLayout || gameplayArea == null) return 0;
        Transform player = PlayerRuntimeReference.ResolvePlayerTransform(
            forceLookup: true);
        if (player == null) return 0;
        ClearResourceNodes();
        ResourceNode[] clickPropPrefabs = config.ClickPropPrefabs;
        if (clickPropPrefabs == null || clickPropPrefabs.Length == 0)
        {
            Debug.LogWarning("[ResourceNode] No ClickProp prefabs configured.", this);
            return 0;
        }
        Physics2D.SyncTransforms();
        var bounds = gameplayArea.PlayableArea.bounds;
        var placed = new List<Vector2>();
        var propsRoot = transform.Find("Sector visual props");
        var props = propsRoot != null ? propsRoot.GetComponentsInChildren<Renderer>() :
            System.Array.Empty<Renderer>();
        int target = Random.Range(5, 9);
        for (int attempt = 0; attempt < 1000 && placed.Count < target; attempt++)
        {
            var position = new Vector2(Random.Range(bounds.min.x, bounds.max.x),
                Random.Range(bounds.min.y, bounds.max.y));
        if (!IsBreakablePositionValid(position, player.position,
                    breakableNormalSitePositions, breakableSpecialSitePosition,
                    breakableExitPosition, placed, 2f, 1f)) continue;
            // Also exclude decoration without colliders and obstacles on other layers.
            bool blocked = false;
            foreach (var prop in props)
            {
                var b = prop.bounds;
                if (position.x >= b.min.x - .65f && position.x <= b.max.x + .65f &&
                    position.y >= b.min.y - .65f && position.y <= b.max.y + .65f)
                { blocked = true; break; }
            }
            if (blocked) continue;
            var filter = new ContactFilter2D { useTriggers = false };
            if (Physics2D.OverlapCircle(position, .65f, filter, breakableOverlapBuffer) > 0)
                continue;
            ResourceNode prefab = clickPropPrefabs[
                Random.Range(0, clickPropPrefabs.Length)];
            if (prefab == null) continue;
            ResourceNode node = Instantiate(
                prefab, position, Quaternion.identity, transform);
            node.name = prefab.name;
            node.Initialize(player, config);
            resourceNodes.Add(node);
            placed.Add(position);
        }
        if (placed.Count < target)
            Debug.LogWarning($"[ResourceNode] Only {placed.Count}/{target} safe positions found.", this);
        return placed.Count;
    }

    private bool SpawnProductionRewardChest(
        Vector2[] normalSitePositions,
        Vector2 specialSitePosition,
        Vector2 exitPosition)
    {
        RunStateManager runState = RunStateManager.Instance;
        int sectorNumber = runState?.CurrentSector?.SectorNumber ?? 0;
        if (runState == null ||
            !runState.ShouldSpawnProductionRewardChest(sectorNumber))
        {
            return false;
        }

        Physics2D.SyncTransforms();
        Bounds bounds = gameplayArea.PlayableArea.bounds;
        Transform player = PlayerRuntimeReference.ResolvePlayerTransform(
            forceLookup: true);
        Vector2 playerPosition = player != null
            ? player.position
            : bounds.center;
        List<Vector2> noOtherRewardChests = new(1);
        int attempts = Mathf.Max(200, config.BreakablePlacementAttempts * 8);

        for (int i = 0; i < attempts; i++)
        {
            Vector2 candidate = new(
                Random.Range(bounds.min.x, bounds.max.x),
                Random.Range(bounds.min.y, bounds.max.y));
            if (!IsBreakablePositionValid(
                    candidate,
                    playerPosition,
                    normalSitePositions,
                    specialSitePosition,
                    exitPosition,
                    noOtherRewardChests,
                    config.BreakablePlayerClearance,
                    1f))
            {
                continue;
            }

            WorldLootChest chest = WorldLootChestSpawner.SpawnChest(config.WorldLootChestPrefab, candidate);
            if (chest == null)
                return false;

            chest.transform.SetParent(transform, true);
            ownedRewardChests.Add(chest);
            if (!runState.TryMarkProductionRewardChestSpawned(sectorNumber))
            {
                chest.gameObject.SetActive(false);
                Destroy(chest.gameObject);
                return false;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log(
                $"[WorldLootChest] Production chest spawned in sector " +
                $"{sectorNumber} at {candidate}.",
                chest);
#endif
            return true;
        }

        Debug.LogError(
            $"[WorldLootChest] No safe placement found in selected sector " +
            $"{sectorNumber}.",
            this);
        return false;
    }

    private int SpawnWorldBreakables(
        Vector2[] normalSitePositions,
        Vector2 specialSitePosition,
        Vector2 exitPosition)
    {
        WorldBreakable prefab = config.BreakablePrefab;
        if (prefab == null)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.LogWarning(
                "[Breakables] requested=0 spawned=0 rejected=0 " +
                "reason=missing-prefab",
                this
            );
#endif
            return 0;
        }

        ClearSpawnedBreakables();

        Bounds bounds = gameplayArea.PlayableArea.bounds;
        Transform playerObject = PlayerRuntimeReference.ResolvePlayerTransform(
            forceLookup: true);
        Vector2 playerPosition = playerObject != null
            ? playerObject.position
            : bounds.center;
        int targetCount = Random.Range(
            config.BreakableMinCount,
            config.BreakableMaxCount + 1
        );
        List<Vector2> placed = new(targetCount);
        int failedAnchors = 0;
        int rejected = 0;
        int fallbackSpawned = 0;

        while (placed.Count < targetCount &&
            failedAnchors < config.BreakablePlacementAttempts)
        {
            Vector2 anchor = new(
                Random.Range(bounds.min.x, bounds.max.x),
                Random.Range(bounds.min.y, bounds.max.y)
            );

            if (!IsBreakablePositionValid(
                    anchor,
                    playerPosition,
                    normalSitePositions,
                    specialSitePosition,
                    exitPosition,
                    placed,
                    config.BreakablePlayerClearance,
                    1f))
            {
                failedAnchors++;
                rejected++;
                continue;
            }

            int patternCount = Random.value < config.BreakableClusterChance
                ? Random.Range(2, 4)
                : 1;
            SpawnBreakable(prefab, anchor);
            placed.Add(anchor);

            for (int i = 1; i < patternCount && placed.Count < targetCount; i++)
            {
                Vector2 clusterPosition = anchor +
                    Random.insideUnitCircle.normalized *
                    Random.Range(
                        config.BreakableSpacing,
                        config.BreakableSpacing * 1.35f
                    );

                if (!IsBreakablePositionValid(
                        clusterPosition,
                        playerPosition,
                        normalSitePositions,
                        specialSitePosition,
                        exitPosition,
                        placed,
                        config.BreakablePlayerClearance,
                        1f))
                {
                    rejected++;
                    continue;
                }

                SpawnBreakable(prefab, clusterPosition);
                placed.Add(clusterPosition);
            }

            failedAnchors = 0;
        }

        int fallbackAttempts = 0;
        while (placed.Count < targetCount &&
            fallbackAttempts < config.BreakablePlacementAttempts)
        {
            fallbackAttempts++;
            Vector2 candidate = new(
                Random.Range(bounds.min.x, bounds.max.x),
                Random.Range(bounds.min.y, bounds.max.y)
            );

            if (!IsBreakablePositionValid(
                    candidate,
                    playerPosition,
                    normalSitePositions,
                    specialSitePosition,
                    exitPosition,
                    placed,
                    config.BreakablePlayerClearance,
                    0.75f))
            {
                rejected++;
                continue;
            }

            SpawnBreakable(prefab, candidate);
            placed.Add(candidate);
            fallbackSpawned++;
        }

        if (placed.Count < targetCount)
        {
            Debug.LogWarning(
                $"[ExplorationSector] Placed {placed.Count}/{targetCount} " +
                "world breakables after exhausting safe positions.",
                this
            );
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        int runtimeVisible = 0;
        for (int i = 0; i < spawnedBreakables.Count; i++)
        {
            WorldBreakable breakable = spawnedBreakables[i];
            if (breakable == null || !breakable.gameObject.activeInHierarchy)
                continue;

            SpriteRenderer[] renderers =
                breakable.GetComponentsInChildren<SpriteRenderer>(false);
            for (int rendererIndex = 0;
                rendererIndex < renderers.Length;
                rendererIndex++)
            {
                if (renderers[rendererIndex] != null &&
                    renderers[rendererIndex].enabled)
                {
                    runtimeVisible++;
                    break;
                }
            }
        }

        Debug.Log(
            $"[Breakables] requested={targetCount} spawned={placed.Count} " +
            $"visible={runtimeVisible} rejected={rejected} " +
            $"fallback={fallbackSpawned} " +
            $"bounds={bounds.size.x:0.#}x{bounds.size.y:0.#}",
            this
        );
#endif

        return placed.Count;
    }

    private bool IsBreakablePositionValid(
        Vector2 position,
        Vector2 playerPosition,
        Vector2[] normalSitePositions,
        Vector2 specialSitePosition,
        Vector2 exitPosition,
        List<Vector2> placed,
        float playerClearance,
        float spacingMultiplier)
    {
        float obstacleClearance = config.BreakableObstacleClearance;
        if (!gameplayArea.IsInsidePlayableArea(position, obstacleClearance) ||
            Vector2.Distance(position, playerPosition) <
                playerClearance ||
            Vector2.Distance(position, specialSitePosition) <
                config.BreakableCriticalClearance ||
            Vector2.Distance(position, exitPosition) <
                config.BreakableCriticalClearance + config.ExitRadius)
        {
            return false;
        }

        for (int i = 0; i < normalSitePositions.Length; i++)
        {
            if (Vector2.Distance(position, normalSitePositions[i]) <
                config.BreakableCriticalClearance)
            {
                return false;
            }
        }

        float minimumSpacingSquared =
            config.BreakableSpacing * Mathf.Clamp01(spacingMultiplier);
        minimumSpacingSquared *= minimumSpacingSquared;
        for (int i = 0; i < placed.Count; i++)
        {
            if ((placed[i] - position).sqrMagnitude < minimumSpacingSquared)
                return false;
        }

        ContactFilter2D filter = new();
        filter.SetLayerMask(config.BreakableObstacleMask);
        filter.useTriggers = false;
        int overlapCount = Physics2D.OverlapCircle(
            position,
            obstacleClearance,
            filter,
            breakableOverlapBuffer
        );
        return overlapCount == 0;
    }

    private WorldBreakable SpawnBreakable(WorldBreakable prefab, Vector2 position)
    {
        WorldBreakable instance = Instantiate(
            prefab,
            position,
            prefab.transform.rotation,
            transform
        );
        instance.name = prefab.name;
        spawnedBreakables.Add(instance);
        return instance;
    }

    private void ClearSpawnedBreakables()
    {
        for (int i = 0; i < spawnedBreakables.Count; i++)
        {
            WorldBreakable breakable = spawnedBreakables[i];
            if (breakable == null)
                continue;

            breakable.gameObject.SetActive(false);
            Destroy(breakable.gameObject);
        }

        spawnedBreakables.Clear();
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool DebugSpawnRewardChestNearPlayer()
    {
        if (!hasBreakableLayout || gameplayArea == null || config == null)
            return false;

        Transform player = PlayerRuntimeReference.ResolvePlayerTransform(
            forceLookup: true);
        if (player == null)
            return false;

        Physics2D.SyncTransforms();
        Vector2 playerPosition = player.position;
        List<Vector2> occupied = new(1);
        for (int i = 0; i < 64; i++)
        {
            Vector2 direction = Random.insideUnitCircle;
            if (direction.sqrMagnitude < 0.001f)
                direction = Vector2.right;
            Vector2 candidate = playerPosition + direction.normalized *
                Random.Range(1.75f, 3.25f);
            if (!IsBreakablePositionValid(
                    candidate,
                    playerPosition,
                    breakableNormalSitePositions,
                    breakableSpecialSitePosition,
                    breakableExitPosition,
                    occupied,
                    1.5f,
                    0.75f))
            {
                continue;
            }

            WorldLootChest chest = WorldLootChestSpawner.SpawnChest(config.WorldLootChestPrefab, candidate);
            if (chest == null)
                return false;
            chest.transform.SetParent(transform, true);
            ownedRewardChests.Add(chest);
            return true;
        }
        return false;
    }

    public bool DebugSpawnCrateNearPlayer()
    {
        if (!hasBreakableLayout || config == null ||
            config.BreakablePrefab == null || gameplayArea == null)
        {
            return false;
        }

        Transform player = PlayerRuntimeReference.ResolvePlayerTransform(
            forceLookup: true);
        if (player == null)
            return false;

        Vector2 playerPosition = player.position;
        List<Vector2> occupied = new(spawnedBreakables.Count);
        for (int i = 0; i < spawnedBreakables.Count; i++)
        {
            if (spawnedBreakables[i] != null &&
                !spawnedBreakables[i].IsBroken)
            {
                occupied.Add(spawnedBreakables[i].transform.position);
            }
        }

        for (int i = 0; i < config.BreakablePlacementAttempts; i++)
        {
            Vector2 direction = Random.insideUnitCircle;
            if (direction.sqrMagnitude < 0.001f)
                direction = Vector2.right;

            Vector2 candidate = playerPosition + direction.normalized *
                Random.Range(1.75f, 3.25f);
            if (!IsBreakablePositionValid(
                    candidate,
                    playerPosition,
                    breakableNormalSitePositions,
                    breakableSpecialSitePosition,
                    breakableExitPosition,
                    occupied,
                    1.5f,
                    0.75f))
            {
                continue;
            }

            SpawnBreakable(config.BreakablePrefab, candidate);
            return true;
        }

        return false;
    }

    public int DebugRespawnSectorBreakables()
    {
        if (!hasBreakableLayout)
            return 0;

        return SpawnWorldBreakables(
            breakableNormalSitePositions,
            breakableSpecialSitePosition,
            breakableExitPosition
        );
    }

    public int DebugBreakAll()
    {
        int brokenCount = 0;
        List<WorldBreakable> snapshot = new(
            WorldBreakable.ActiveInstances
        );

        for (int i = 0; i < snapshot.Count; i++)
        {
            if (snapshot[i] != null &&
                snapshot[i].TakeDamage(float.MaxValue, snapshot[i].transform.position))
            {
                brokenCount++;
            }
        }

        return brokenCount;
    }
#endif

    private bool ValidateDependencies()
    {
        if (config == null || gameplayArea == null ||
            gameplayArea.PlayableArea == null || enemySpawner == null ||
            eventSpawner == null || anomalyController == null ||
            runFlow == null || config.ThreatConfig == null)
        {
            Debug.LogError(
                "[ExplorationSector] Production configuration or runtime " +
                "dependencies are missing.",
                this
            );
            return false;
        }

        if (config.NormalAnomalies == null ||
            config.NormalAnomalies.Length == 0 ||
            config.SpecialPowerPool == null ||
            config.SpecialPowerPool.Length == 0)
        {
            Debug.LogError(
                "[ExplorationSector] Site pools are empty.",
                this
            );
            return false;
        }

        return true;
    }

    private bool BuildLayout(
        out Vector2[] normalPositions,
        out Vector2[] normalSizes,
        out Vector2 specialPosition,
        out Vector2 specialSize,
        out Vector2 exitPosition,
        out LayoutDiagnostics diagnostics)
    {
        normalPositions = new Vector2[NormalSiteCount];
        normalSizes = new Vector2[NormalSiteCount];
        specialPosition = default;
        specialSize = default;
        exitPosition = default;
        diagnostics = default;

        Bounds bounds = gameplayArea.PlayableArea.bounds;
        Rect playable = new(bounds.min, bounds.size);
        if (!layoutSpawnPosition.HasValue)
            layoutSpawnPosition =
                PlayerRuntimeReference.ResolvePlayerTransform()?.position ??
                bounds.center;
        Vector2 playerPosition = layoutSpawnPosition.Value;

        // Reserve a clear footprint inside the arena, within travel distance of the spawn.
        Physics2D.SyncTransforms();
        Rect exitArea = InsetRect(playable, config.EdgePadding + config.ExitRadius + 0.5f);
        float arenaReach = GetMaximumCornerDistance(exitArea, playerPosition);
        float minimumDistance = Mathf.Max(14f, arenaReach * 0.3f);
        float maximumDistance = Mathf.Max(minimumDistance + 1f, arenaReach * 0.7f);
        bool exitFound = false;
        for (int attempt = 0; attempt < LayoutAttempts; attempt++)
        {
            exitPosition = hasBreakableLayout ? breakableExitPosition : new Vector2(
                Random.Range(exitArea.xMin, exitArea.xMax), Random.Range(exitArea.yMin, exitArea.yMax));
            float distance = Vector2.Distance(exitPosition, playerPosition);
            if (distance < minimumDistance || distance > maximumDistance) continue;
            if (!IsFootprintClear(exitPosition, Vector2.one * (config.ExitRadius * 2f), true)) continue;
            exitFound = true;
            break;
        }
        if (!exitFound) return false;

        SiteRegion[] regions = CreateMosaicRegions(playable, playerPosition, out int specialIndex);
        ApplyLayout(regions, specialIndex, normalPositions, normalSizes, out specialPosition, out specialSize);
        diagnostics = new LayoutDiagnostics(1, SampleCoverage(playable, regions),
            Vector2.Distance(playerPosition, specialPosition), GetMaximumCornerDistance(playable, playerPosition),
            SampleNormalShareOnSpecialLine(playerPosition, regions, specialIndex),
            GetExitMembership(exitPosition, regions, specialIndex), false);
        return true;
    }

    internal static SiteRegion[] CreateMosaicRegions(Rect area, Vector2 spawn, out int specialIndex)
    {
        // A single neutral spawn rectangle is the only hole in the partition.
        Vector2 safeHalf = new(area.width * Random.Range(0.08f, 0.11f),
            area.height * Random.Range(0.08f, 0.11f));
        Rect safe = Rect.MinMaxRect(Mathf.Max(area.xMin, PartitionCoordinate(spawn.x - safeHalf.x)),
            Mathf.Max(area.yMin, PartitionCoordinate(spawn.y - safeHalf.y)), Mathf.Min(area.xMax, PartitionCoordinate(spawn.x + safeHalf.x)),
            Mathf.Min(area.yMax, PartitionCoordinate(spawn.y + safeHalf.y)));
        var cells = new List<Rect>();
        // Alternating windings vary the T-junctions without overlaps or seams.
        if (Random.value < 0.5f)
        {
            cells.Add(Rect.MinMaxRect(area.xMin, safe.yMax, safe.xMax, area.yMax));
            cells.Add(Rect.MinMaxRect(safe.xMax, safe.yMin, area.xMax, area.yMax));
            cells.Add(Rect.MinMaxRect(safe.xMin, area.yMin, area.xMax, safe.yMin));
            cells.Add(Rect.MinMaxRect(area.xMin, area.yMin, safe.xMin, safe.yMax));
        }
        else
        {
            cells.Add(Rect.MinMaxRect(safe.xMin, safe.yMax, area.xMax, area.yMax));
            cells.Add(Rect.MinMaxRect(safe.xMax, area.yMin, area.xMax, safe.yMax));
            cells.Add(Rect.MinMaxRect(area.xMin, area.yMin, safe.xMax, safe.yMin));
            cells.Add(Rect.MinMaxRect(area.xMin, safe.yMin, safe.xMin, area.yMax));
        }
        // Leave one broad territory whole for the Special; split each of the other three.
        specialIndex = Random.Range(0, cells.Count);
        Rect special = cells[specialIndex];
        cells.RemoveAt(specialIndex);
        var regions = new List<SiteRegion>();
        foreach (Rect cell in cells)
        {
            float split = Random.Range(0.38f, 0.62f);
            bool vertical = cell.width > cell.height * Random.Range(0.85f, 1.15f);
            Rect first, second;
            if (vertical)
            {
                float cut = PartitionCoordinate(Mathf.Lerp(cell.xMin, cell.xMax, split));
                first = Rect.MinMaxRect(cell.xMin, cell.yMin, cut, cell.yMax);
                second = Rect.MinMaxRect(cut, cell.yMin, cell.xMax, cell.yMax);
            }
            else
            {
                float cut = PartitionCoordinate(Mathf.Lerp(cell.yMin, cell.yMax, split));
                first = Rect.MinMaxRect(cell.xMin, cell.yMin, cell.xMax, cut);
                second = Rect.MinMaxRect(cell.xMin, cut, cell.xMax, cell.yMax);
            }
            regions.Add(new SiteRegion(first.center, first.size));
            regions.Add(new SiteRegion(second.center, second.size));
        }
        // Type assignment uses the existing shuffled pool against a shuffled territory order.
        Shuffle(regions);
        specialIndex = regions.Count;
        regions.Add(new SiteRegion(special.center, special.size));
        return regions.ToArray();
    }

    // Shared cuts must survive the Rect -> center/size -> mesh/collider round trip
    // identically on both sides. This sub-pixel binary precision adds no gap/inset.
    private static float PartitionCoordinate(float value) => Mathf.Round(value * 4096f) / 4096f;

    private static float DistanceToRect(Vector2 point, Rect rect) => Vector2.Distance(point,
        new Vector2(Mathf.Clamp(point.x, rect.xMin, rect.xMax), Mathf.Clamp(point.y, rect.yMin, rect.yMax)));

    private bool IsFootprintClear(Vector2 position, Vector2 size, bool ignoreExit = false)
    {
        Vector2 half = size * 0.5f + Vector2.one * 0.25f;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
            if (!gameplayArea.IsInsidePlayableArea(position + new Vector2(x * half.x, y * half.y))) return false;
        foreach (var hit in Physics2D.OverlapBoxAll(position, half * 2f, 0f))
        {
            if (hit == gameplayArea.PlayableArea || hit == gameplayArea.SpawnArea) continue;
            // Actors are transient; only the static footprint constrains sector layout.
            if (hit.GetComponentInParent<EnemyHealth>() != null) continue;
            var hitEvent = hit.GetComponentInParent<WorldEvent>();
            if (hitEvent != null && layoutIgnoredEvents.Contains(hitEvent)) continue;
            if (ignoreExit && hit.GetComponentInParent<ProductionSectorExit>() != null) continue;
            if (!hit.isTrigger || hit.GetComponentInParent<WorldEvent>() != null ||
                hit.GetComponentInParent<ResourceNode>() != null ||
                hit.GetComponentInParent<ProductionSectorExit>() != null) return false;
        }
        Rect footprint = new(position - half, half * 2f);
        var reserved = new List<Rect>();
        foreach (var worldEvent in eventSpawner.SpawnedEvents)
            if (worldEvent != null && !layoutIgnoredEvents.Contains(worldEvent)) worldEvent.CollectReservedFootprints(reserved);
        if (reserved.Exists(rect => rect.Overlaps(footprint))) return false;
        foreach (var worldEvent in eventSpawner.SpawnedEvents)
            if (worldEvent != null && !layoutIgnoredEvents.Contains(worldEvent) && worldEvent.gameObject.activeInHierarchy &&
                DistanceToRect(worldEvent.transform.position, footprint) <
                eventSpawner.GetSiteEventFootprintRadius(worldEvent) + 0.5f) return false;
        return true;
    }

    private static float SampleCoverage(Rect playable, SiteRegion[] regions)
    {
        int covered = 0;
        int total = CoverageGridSize * CoverageGridSize;

        for (int y = 0; y < CoverageGridSize; y++)
        {
            for (int x = 0; x < CoverageGridSize; x++)
            {
                Vector2 point = new(
                    Mathf.Lerp(playable.xMin, playable.xMax,
                        (x + 0.5f) / CoverageGridSize),
                    Mathf.Lerp(playable.yMin, playable.yMax,
                        (y + 0.5f) / CoverageGridSize)
                );

                for (int i = 0; i < regions.Length; i++)
                {
                    if (!regions[i].Bounds.Contains(point))
                        continue;

                    covered++;
                    break;
                }
            }
        }

        return covered / (float)total;
    }

    private static float SampleNormalShareOnSpecialLine(
        Vector2 playerPosition,
        SiteRegion[] regions,
        int specialIndex)
    {
        int normalSamples = 0;

        for (int sample = 0; sample < SpecialLineSamples; sample++)
        {
            float t = (sample + 0.5f) / SpecialLineSamples;
            Vector2 point = Vector2.Lerp(
                playerPosition,
                regions[specialIndex].Center,
                t
            );

            for (int i = 0; i < regions.Length; i++)
            {
                if (i == specialIndex || !regions[i].Bounds.Contains(point))
                    continue;

                normalSamples++;
                break;
            }
        }

        return normalSamples / (float)SpecialLineSamples;
    }

    private static void ApplyLayout(
        SiteRegion[] regions,
        int specialIndex,
        Vector2[] normalPositions,
        Vector2[] normalSizes,
        out Vector2 specialPosition,
        out Vector2 specialSize)
    {
        specialPosition = regions[specialIndex].Center;
        specialSize = regions[specialIndex].Size;
        int normal = 0;

        for (int i = 0; i < regions.Length; i++)
        {
            if (i == specialIndex)
                continue;

            normalPositions[normal] = regions[i].Center;
            normalSizes[normal] = regions[i].Size;
            normal++;
        }
    }

    private static string GetExitMembership(
        Vector2 exitPosition,
        SiteRegion[] regions,
        int specialIndex)
    {
        for (int i = 0; i < regions.Length; i++)
        {
            if (!regions[i].Bounds.Contains(exitPosition))
                continue;

            return i == specialIndex ? "SPECIAL" : "NORMAL";
        }

        return "NONE";
    }

    private static Rect InsetRect(Rect source, float inset)
    {
        float safeInset = Mathf.Clamp(
            inset,
            0f,
            Mathf.Min(source.width, source.height) * 0.45f
        );
        return new Rect(
            source.xMin + safeInset,
            source.yMin + safeInset,
            source.width - safeInset * 2f,
            source.height - safeInset * 2f
        );
    }

    private static float GetMaximumCornerDistance(
        Rect area,
        Vector2 position)
    {
        Vector2[] corners = GetCorners(area);
        float maximum = 0f;

        for (int i = 0; i < corners.Length; i++)
            maximum = Mathf.Max(maximum, Vector2.Distance(position, corners[i]));

        return maximum;
    }

    private static Vector2[] GetCorners(Rect area) => new[]
    {
        new Vector2(area.xMin, area.yMin),
        new Vector2(area.xMin, area.yMax),
        new Vector2(area.xMax, area.yMin),
        new Vector2(area.xMax, area.yMax)
    };

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private static void LogLayoutDiagnostics(
        LayoutDiagnostics diagnostics,
        AnomalyPowerType specialPower,
        Vector2[] normalPositions,
        Vector2[] normalSizes,
        Vector2 specialPosition,
        Vector2 specialSize,
        Vector2 exitPosition)
    {
        string fallback = diagnostics.UsedFallback ? " (fallback)" : string.Empty;
        Debug.Log(
            "SECTOR LAYOUT\n" +
            $"Coverage: {diagnostics.Coverage:P1}\n" +
            $"Player: {PlayerRuntimeReference.ResolvePlayerTransform()?.position}\n" +
            $"Normal 1: center {normalPositions[0]}, size {normalSizes[0]}\n" +
            $"Normal 2: center {normalPositions[1]}, size {normalSizes[1]}\n" +
            $"Normal 3: center {normalPositions[2]}, size {normalSizes[2]}\n" +
            $"Special {specialPower}: center {specialPosition}, size " +
            $"{specialSize}, distance {diagnostics.SpecialDistance:F1}/" +
            $"{diagnostics.MaximumTravelDistance:F1}\n" +
            $"Line-to-Special in Normal: {diagnostics.NormalLineShare:P0}\n" +
            $"Exit: {exitPosition}, inside {diagnostics.ExitMembership}\n" +
            $"Attempts: {diagnostics.Attempts}{fallback}"
        );
    }
#endif

    // Preserve the selected multiset (including weighted duplicates and guarantees).
    // Special stays fixed; only normal objectives may exchange territories.
    private bool TryAssignSiteEvents(List<WorldEvent> pool, Vector2[] positions, Vector2[] sizes,
        Vector2 specialPosition, Vector2 specialSize, out List<WorldEvent> assigned, out string error)
    {
        assigned = new List<WorldEvent>();
        error = null;
        if (pool.Count == 0) { error = "Selected event pool is empty."; return false; }
        for (int i = 0; i < TotalSiteCount; i++) assigned.Add(pool[i % pool.Count]);
        var selected = assigned.ToArray();
        var compatible = new bool[TotalSiteCount, TotalSiteCount];
        var rejected = new List<string>();
        var probeRoot = new GameObject("Site admission probes");
        probeRoot.SetActive(false);
        try
        {
            for (int choice = 0; choice < TotalSiteCount; choice++)
            {
                // Rocket Storm searches every legal arena center independently of its beacon.
                // Other events retain their existing origin-dependent spawn/retry contract.
                if (selected[choice] is not RocketStormEvent)
                {
                    for (int slot = 0; slot < TotalSiteCount; slot++) compatible[choice, slot] = true;
                    continue;
                }
                for (int slot = 0; slot < TotalSiteCount; slot++)
                {
                    if ((choice == NormalSiteCount) != (slot == NormalSiteCount)) continue;
                    Vector2 position = slot < NormalSiteCount ? positions[slot] : specialPosition;
                    Vector2 size = slot < NormalSiteCount ? sizes[slot] : specialSize;
                    WorldEvent probe = Instantiate(selected[choice], position, Quaternion.identity, probeRoot.transform);
                    try
                    {
                        probe.ConfigureSitePlacement(position, size);
                        compatible[choice, slot] = probe.TryPreparePlacement(
                            eventSpawner.CreatePlacementContext(probe), out string reason);
                        if (!compatible[choice, slot])
                            rejected.Add($"{selected[choice].name} choice={choice} slot={slot} center={position:F5} size={size:F5}: {reason}");
                    }
                    finally
                    {
                        probe.DisposeForOwnerReset();
                        // Keep deferred-destruction probes inactive and out of physics queries.
                        Destroy(probe.gameObject);
                    }
                }
            }
        }
        finally { Destroy(probeRoot); }

        var order = new int[TotalSiteCount];
        var used = new bool[TotalSiteCount];
        bool Search(int slot)
        {
            if (slot == TotalSiteCount) return true;
            // Try the original assignment first to avoid unnecessary changes.
            for (int offset = 0; offset < TotalSiteCount; offset++)
            {
                int choice = (slot + offset) % TotalSiteCount;
                if (used[choice] || !compatible[choice, slot] ||
                    ((choice == NormalSiteCount) != (slot == NormalSiteCount))) continue;
                used[choice] = true;
                order[slot] = choice;
                if (Search(slot + 1)) return true;
                used[choice] = false;
            }
            return false;
        }
        if (!Search(0))
        {
            error = "No permutation of selected normal objectives preserves Rocket Storm admission and fixed Special. " +
                string.Join("; ", rejected);
            return false;
        }
        for (int slot = 0; slot < TotalSiteCount; slot++) assigned[slot] = selected[order[slot]];
        return true;
    }

    private List<WorldEvent> BuildSiteEventPool(Vector2[] siteSizes)
    {
        List<WorldEvent> result = new();
        IReadOnlyList<WorldEvent> prefabs = eventSpawner.EventPrefabs;

        if (prefabs == null)
            return result;

        for (int i = 0; i < prefabs.Count; i++)
        {
            WorldEvent prefab = prefabs[i];

            if (prefab != null && prefab.AllowedInSite && eventSpawner.IsEventPrefabEnabled(prefab))
                result.Add(prefab);
        }

        var runConfig = RunStateManager.Instance?.CurrentConfig?.ValidateContentAvailability();
        if (runConfig != null && runConfig != RunConfig.Default && result.Count > 0)
        {
            // Required events occupy deterministic site slots before weighted content.
            // Revalidate carried run snapshots against today's authored availability.
            var required = new List<WorldEvent>();
            foreach (var prefab in runConfig.Content.GuaranteedEvents)
                if (prefab != null && prefab.AvailableInProduction) required.Add(prefab);
            var eligible = result.FindAll(prefab => runConfig.EventWeight(prefab) > 0f);
            if (eligible.Count == 0 && required.Count == 0)
            {
                Shuffle(result);
                return result;
            }
            if (required.Count > TotalSiteCount) throw new System.InvalidOperationException("Too many guaranteed events for exploration sites.");
            var slots = new List<int>();
            for (int i = 0; i < siteSizes.Length; i++) slots.Add(i);
            slots.Sort((a, b) => (siteSizes[b].x * siteSizes[b].y).CompareTo(siteSizes[a].x * siteSizes[a].y));
            slots.Add(NormalSiteCount);
            var weighted = new List<WorldEvent>(new WorldEvent[TotalSiteCount]);
            for (int i = 0; i < required.Count; i++)
            {
                var prefab = required[i];
                if (!prefab.AllowedInSite || !eventSpawner.IsEventPrefabEnabled(prefab))
                    throw new System.InvalidOperationException("Guaranteed event is not supported by this exploration profile: " + prefab.name);
                weighted[slots[i]] = prefab;
            }
            // GDD 5.2. Finish one pass over the eligible pool before drawing repeats.
            // A guaranteed event already counts towards the first pass.
            var remaining = eligible.FindAll(prefab => !required.Contains(prefab));
            for (int i = 0; i < TotalSiteCount; i++)
            {
                float roll = Random.value; // Keep one draw per slot, including reserved ones.
                if (weighted[i] != null) continue;
                if (remaining.Count == 0) remaining.AddRange(eligible);
                var pick = RunWeightedSelection.Select(remaining, runConfig.EventWeight, roll);
                weighted[i] = pick != null ? pick : required[0];
                remaining.RemoveAll(candidate => candidate == pick);
            }
            return weighted;
        }
        Shuffle(result);
        return result;
    }

    private LocalAnomalyData[] BuildNormalAnomalyPool()
    {
        LocalAnomalyData[] source = config.NormalAnomalies;
        LocalAnomalyData[] result = new LocalAnomalyData[source.Length];
        System.Array.Copy(source, result, source.Length);
        var runConfig = RunStateManager.Instance?.CurrentConfig?.ValidateContentAvailability();
        if (runConfig != null && runConfig != RunConfig.Default)
        {
            for (int i = 0; i < result.Length; i++)
                result[i] = RunWeightedSelection.Select(source, runConfig.AnomalyWeight, Random.value) ?? source[i];
            return result;
        }

        for (int i = result.Length - 1; i > 0; i--)
        {
            int swap = Random.Range(0, i + 1);
            (result[i], result[swap]) = (result[swap], result[i]);
        }

        return result;
    }

    private AnomalyPowerType SelectSpecialPower()
    {
        RunStateManager runState = RunStateManager.Instance;
        if (runState != null && !runState.AnomalyInventory.IsEmpty)
            return runState.AnomalyInventory.CurrentItem.PowerType;

        return RunDevelopmentOverrides.SpecialPower ??
            config.SpecialPowerPool[Random.Range(0, config.SpecialPowerPool.Length)];
    }

    private static void Shuffle<T>(List<T> values)
    {
        for (int i = values.Count - 1; i > 0; i--)
        {
            int swap = Random.Range(0, i + 1);
            (values[i], values[swap]) = (values[swap], values[i]);
        }
    }
}
