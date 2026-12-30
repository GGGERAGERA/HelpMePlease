using Random = GameplayRandom.SpawnRandom;
using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class EnemySpawnStage
{
    public float startTime;
    public GameObject[] enemyPrefabs;
}

public partial class EnemySpawner : MonoBehaviour
{
    private static Collider2D[] additionalWaveOverlapBuffer =
        new Collider2D[32];

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [Header("Feel Test Production Prefab Catalog")]
    [SerializeField] private GameObject debugBasicPrefab;
    [SerializeField] private GameObject debugElitePrefab;
    [SerializeField] private GameObject debugShooterPrefab;
#endif
    [Header("Legacy Spawn Settings")]
    [Tooltip("Used when the selected level has no EnemySpawnProfile.")]
    public GameObject[] enemyPrefabs;
    public float spawnInterval = 2f;
    public int maxEnemies = 10;

    [Header("Spawn Distance")]
    public float minSpawnDistance = 5f;
    public float maxSpawnDistance = 12f;
    public float spawnRadius = 360f;
    [SerializeField, Min(1)] private int spawnPositionAttempts = 16;
    [SerializeField] private GameplayAreaService gameplayArea;

    [Header("Enemy Projectile Pools")]
    [SerializeField, Min(0)] private int projectilePrewarmPerPrefab = 24;
    [SerializeField, Min(1)] private int projectilePoolMaximum = 256;

    [Header("Enemy Feedback Pools")]
    [SerializeField, Min(0)] private int feedbackPrewarmPerPrefab = 16;
    [SerializeField, Min(1)] private int feedbackPoolMaximum = 256;

    [Header("Legacy Difficulty Scaling")]
    [SerializeField] private float difficultyIncreaseInterval = 30f;
    [SerializeField] private float spawnRateMultiplier = 0.9f;
    [SerializeField] private float enemyHealthMultiplier = 1.1f;
    [SerializeField] private float enemySpeedMultiplier = 1.1f;
    [SerializeField, Min(0)] private int maxEnemiesIncreasePerStep = 5;
    [SerializeField, Min(1)] private int legacyStepsPerBatchIncrease = 1;

    [Header("Spawn Density Scaling")]
    [SerializeField, Min(1)] private int baseEnemiesPerCycle = 1;
    [SerializeField, Min(1)] private int phasesPerBatchIncrease = 2;
    [SerializeField, Min(0.01f)] private float spawnPressurePerBatchIncrease = 0.5f;
    [SerializeField, Min(1)] private int maxEnemiesPerCycle = 4;

    [Header("Difficulty Limits")]
    [SerializeField] private float minSpawnInterval = 0.4f;
    [SerializeField] private float maxHealthMultiplier = 3f;
    [SerializeField] private float maxSpeedMultiplier = 1.8f;
    [SerializeField, Min(1)] private int maxAliveLimit = 120;

    [Header("Legacy Spawn Stages")]
    [SerializeField] private EnemySpawnStage[] spawnStages;

    private sealed class SpawnedEnemy
    {
        public GameObject instance;
        public GameObject sourcePrefab;
        public string enemyId;
        public EnemyMovement movement;
        public float baseSpeedMultiplier;
    }

    private readonly List<SpawnedEnemy> activeEnemies = new();
    private EnemySpawnPools spawnPools;
    private EnemySpawnPools Pools => spawnPools ??= new EnemySpawnPools(this,
        projectilePrewarmPerPrefab, projectilePoolMaximum, feedbackPrewarmPerPrefab, feedbackPoolMaximum);
    private static readonly Unity.Profiling.ProfilerMarker SpawnProfileMarker = new("Subject42.EnemySpawner.Spawn");
    private static readonly Unity.Profiling.ProfilerMarker CycleProfileMarker = new("Subject42.EnemySpawner.Cycle");

    private Transform player;
    private CharacterSpawner characterSpawner;
    public void BindScene(CharacterSpawner characters, GameplayAreaService area)
    {
        characterSpawner = characters;
        gameplayArea = area;
    }
    private EnemySpawnProfile spawnProfile;
    private EnemySpawnPhase activePhase;
    private int activePhaseIndex = -1;
    private int currentRunLevel = 1;

    private float spawnTimer;
    private float difficultyTimer;
    private float runTime;
    private float nextCarrierCheck;
    private int legacyDifficultySteps;
    private bool spawningEnabled = true;
    private bool initialized;

    private float currentHealthMultiplier = 1f;
    private float currentSpeedMultiplier = 1f;
    private float currentSpawnPressure = 1f;
    private float worldRuleSpawnPressureMultiplier = 1f;
    private float worldEventSpawnPressureMultiplier = 1f;
    private float worldAccelerationMultiplier = 1f;

    private bool runThreatControlsPhase;
    private float runThreatSpawnIntervalMultiplier = 1f;
    private int runThreatMaxAliveCap;
    private int runThreatBatchSize = 1;

    public float WorldEventSpawnPressureMultiplier =>
        worldEventSpawnPressureMultiplier;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool IsSpawningEnabled => spawningEnabled;
    public int DebugTrackedEnemyCount => activeEnemies.Count;
#endif

    private float baseSpawnInterval;
    private int baseMaxEnemies;
    private float baseHealthMultiplier;
    private float baseSpeedMultiplier;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private bool debugFixedExplorationPressure;
#endif

    private void Start()
    {
        player = characterSpawner != null ? characterSpawner.SpawnedPlayer?.transform : PlayerRuntimeReference.CachedPlayer?.transform;
        ResolveGameplayArea();
        if (!initialized) CaptureBaseSettings();
        Pools.Prewarm(enemyPrefabs);
        ResetAssaultEvents();
    }

    private void Update()
    {
        if (!spawningEnabled || Time.timeScale == 0f)
            return;
        if (TutorialController.IsTutorialSector) return;

        if (player == null)
            player = characterSpawner != null ? characterSpawner.SpawnedPlayer?.transform : PlayerRuntimeReference.CachedPlayer?.transform;

        if (player == null)
            return;

        runTime += Time.deltaTime;
        if (runTime >= nextCarrierCheck)
        {
            nextCarrierCheck = runTime + .25f;
            TryPromoteCarrier();
        }
        if (!TutorialController.IsActive) UpdateAssaultEvents();
        if (!runThreatControlsPhase)
            UpdateActivePhase();

        if (spawnProfile != null && activePhase == null)
            return;

        if (spawnProfile == null)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!debugFixedExplorationPressure)
#endif
                UpdateLegacyDifficulty();
        }

        if (IsAssaultBreathing)
        {
            spawnTimer = 0f;
            return;
        }
        float refillSpeed = NormalRefillMultiplier;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        refillSpeed *= debugCaptureDensity;
#endif
        spawnTimer += Time.deltaTime * refillSpeed;

        if (spawnTimer < GetCurrentSpawnInterval())
            return;

        spawnTimer = 0f;
        SpawnCycle();
    }

    public void SetSpawnProfile(EnemySpawnProfile profile, int runLevel)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ResetSpawnExperiments();
#endif
        spawnProfile = profile;
        currentRunLevel = Mathf.Max(1, runLevel);
        activePhase = null;
        activePhaseIndex = -1;
        runThreatControlsPhase = false;
        runThreatSpawnIntervalMultiplier = 1f;
        runThreatMaxAliveCap = 0;
        runThreatBatchSize = 1;
        runTime = 0f;
        nextCarrierCheck = 6f;
        spawnTimer = 0f;
        ResetAssaultEvents();
        legacyDifficultySteps = 0;

        if (spawnProfile == null)
        {
            Debug.Log("[EnemySpawner] No spawn profile selected; using legacy Inspector settings.");
            return;
        }

        Pools.Prewarm(spawnProfile);
        UpdateActivePhase();
    }

    public void SetRunThreatPreset(
        int presetIndex,
        float spawnIntervalMultiplier,
        int maxAliveCap,
        int batchSize)
    {
        runThreatControlsPhase = true;
        runThreatSpawnIntervalMultiplier = Mathf.Max(
            0.1f,
            spawnIntervalMultiplier
        );
        runThreatMaxAliveCap = Mathf.Clamp(
            maxAliveCap,
            1,
            Mathf.Min(40, Mathf.Max(1, maxAliveLimit))
        );
        runThreatBatchSize = Mathf.Clamp(
            batchSize,
            1,
            Mathf.Max(1, maxEnemiesPerCycle)
        );

        ApplyProfilePhase(presetIndex);
    }

    public void SetLevelScaling(
        float healthMultiplier,
        float speedMultiplier,
        float spawnPressure)
    {
        if (!initialized)
            CaptureBaseSettings();

        currentHealthMultiplier = Mathf.Max(0.1f, healthMultiplier);
        currentSpeedMultiplier = Mathf.Max(0.1f, speedMultiplier);
        currentSpawnPressure = Mathf.Max(0.1f, spawnPressure);

        if (spawnProfile == null)
        {
            spawnInterval = Mathf.Max(
                minSpawnInterval,
                baseSpawnInterval / currentSpawnPressure
            );
            maxEnemies = Mathf.Clamp(
                Mathf.RoundToInt(baseMaxEnemies * currentSpawnPressure),
                baseMaxEnemies,
                Mathf.Max(baseMaxEnemies, maxAliveLimit)
            );
        }

        Debug.Log(
            $"[EnemySpawner] Level scaling: HP x{currentHealthMultiplier:F2}, " +
            $"speed x{currentSpeedMultiplier:F2}, pressure x{currentSpawnPressure:F2}."
        );
    }

    public void StopSpawning()
    {
        EndAssault();
        breathRemaining = recoveryRemaining = 0f;
        spawnTimer = 0f;
        spawningEnabled = false;
        CancelPendingAssault();
        Debug.Log("[EnemySpawner] Spawning stopped.");
    }

    private void OnEnable() => RunStateManager.EnsureExists().RegisterSceneCleanup(ReleaseRunScene);
    private void OnDisable()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ResetSpawnExperiments();
#endif
        RunStateManager.Instance?.UnregisterSceneCleanup(ReleaseRunScene);
        CancelPendingAssault();
    }

    private void ReleaseRunScene()
    {
        StopSpawning();
        enabled = false;
    }

    public void ResumeSpawning()
    {
        spawningEnabled = true;
        Debug.Log("[EnemySpawner] Spawning resumed.");
    }

    public EnemyHealth SpawnTutorialEnemy(Vector3 origin)
    {
        var candidates = new List<GameObject>();
        if (enemyPrefabs != null) candidates.AddRange(enemyPrefabs);
        if (spawnProfile?.Phases != null)
            foreach (var phase in spawnProfile.Phases)
                if (phase?.enemies != null)
                    foreach (var entry in phase.enemies) if (entry?.enemyPrefab != null) candidates.Add(entry.enemyPrefab);
        if (spawnStages != null)
            foreach (var stage in spawnStages) if (stage?.enemyPrefabs != null) candidates.AddRange(stage.enemyPrefabs);
        var prefab = candidates.Find(candidate => candidate != null &&
            candidate.GetComponent<EnemyHealth>() is { HasExperienceLoot: true } &&
            candidate.GetComponent<EnemyChaseMovement>() != null &&
            candidate.GetComponent<EnemyShooterMovement>() == null &&
            candidate.GetComponent<EnemyBomberMovement>() == null &&
            candidate.GetComponent<EyesEnemyBehaviour>() == null &&
            candidate.GetComponent<TurretEnemyBehaviour>() == null &&
            !(candidate.GetComponent<EnemyIdentity>()?.EnemyId ?? "").StartsWith("Elite_", System.StringComparison.OrdinalIgnoreCase));
        var spawned = SpawnSpecificEnemyAround(prefab, origin, 5f, 7f, 4.5f);
        var health = spawned != null ? spawned.GetComponent<EnemyHealth>() : null;
        if (health != null)
        {
            health.SetRuntimeMaxHealth(2f);
            spawned.GetComponent<EnemyMovement>()?.SetSpeedMultiplier(0.35f);
        }
        return health;
    }

    public void SetWorldAcceleration(float multiplier)
    {
        worldAccelerationMultiplier = Mathf.Max(0.1f, multiplier);
        RefreshActiveEnemySpeeds();
    }

    public void SetWorldRuleSpawnPressureMultiplier(float multiplier)
    {
        worldRuleSpawnPressureMultiplier = Mathf.Max(0.1f, multiplier);
    }

    public void SetWorldEventSpawnPressureMultiplier(float multiplier)
    {
        worldEventSpawnPressureMultiplier = Mathf.Max(0.1f, multiplier);
    }

    public void ResetForNewLevel()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ResetSpawnExperiments();
#endif
        ResetAssaultEvents();
        spawnTimer = 0f;
        difficultyTimer = 0f;
        runTime = 0f;
        nextCarrierCheck = 6f;
        activePhase = null;
        activePhaseIndex = -1;
        legacyDifficultySteps = 0;
        worldEventSpawnPressureMultiplier = 1f;
        runThreatControlsPhase = false;
        runThreatSpawnIntervalMultiplier = 1f;
        runThreatMaxAliveCap = 0;
        runThreatBatchSize = 1;
        spawningEnabled = true;
    }

    public void ResetSpawner()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        ResetSpawnExperiments();
#endif
        ResetAssaultEvents();
        if (!initialized)
            CaptureBaseSettings();

        spawnInterval = baseSpawnInterval;
        maxEnemies = baseMaxEnemies;
        currentHealthMultiplier = baseHealthMultiplier;
        currentSpeedMultiplier = baseSpeedMultiplier;
        currentSpawnPressure = 1f;
        worldRuleSpawnPressureMultiplier = 1f;
        worldEventSpawnPressureMultiplier = 1f;
        legacyDifficultySteps = 0;
        runThreatControlsPhase = false;
        runThreatSpawnIntervalMultiplier = 1f;
        runThreatMaxAliveCap = 0;
        runThreatBatchSize = 1;
    }

    public void SpawnAdditionalWave(
        Vector3 origin,
        int enemyCount,
        float minDistance = 1f,
        float maxDistance = 3f,
        float minimumDistanceFromPlayer = 0f)
    {
        if (!spawningEnabled) return;

        if (gameplayArea == null)
            ResolveGameplayArea();

        if (player == null)
            player = PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true);

        RemoveDestroyedEnemies();

        int count = Mathf.Max(0, enemyCount);

        for (int i = 0; i < count; i++)
        {
            GameObject selectedPrefab = activePhase != null
                ? SelectWeightedEnemyFromPool(activePhase, false)
                : SelectLegacyEnemy();

            if (selectedPrefab == null ||
                gameplayArea == null ||
                !TryGetAdditionalWaveSpawnPosition(
                    origin,
                    minDistance,
                    maxDistance,
                    minimumDistanceFromPlayer,
                    0f,
                    out Vector3 spawnPosition))
            {
                break;
            }

            SpawnEnemyAtInternal(selectedPrefab, spawnPosition, true, false);
        }
    }

    private bool TryGetAdditionalWaveSpawnPosition(
        Vector3 origin,
        float minDistance,
        float maxDistance,
        float minimumDistanceFromPlayer,
        float spawnClearance,
        out Vector3 spawnPosition)
    {
        float safePlayerDistance = Mathf.Max(0f, minimumDistanceFromPlayer);
        float minimumRadius = Mathf.Max(0f, minDistance);
        float maximumRadius = Mathf.Max(minimumRadius, maxDistance);

        for (int i = 0; i < Mathf.Max(1, spawnPositionAttempts); i++)
        {
            if (!gameplayArea.TryGetSpawnPosition(
                    origin,
                    minDistance,
                    maxDistance,
                    1,
                    out Vector3 candidate))
            {
                continue;
            }

            float originDistance = Vector2.Distance(candidate, origin);

            if (originDistance < minimumRadius ||
                originDistance > maximumRadius)
            {
                continue;
            }

            if (player != null &&
                Vector2.Distance(candidate, player.position) <
                safePlayerDistance)
            {
                continue;
            }

            if (!IsAdditionalWaveSpawnPositionClear(
                    candidate,
                    spawnClearance))
            {
                continue;
            }

            spawnPosition = candidate;
            return true;
        }

        spawnPosition = default;
        return false;
    }

    private static bool IsAdditionalWaveSpawnPositionClear(
        Vector2 position,
        float clearance)
    {
        float safeClearance = Mathf.Max(0f, clearance);

        if (safeClearance <= 0f)
            return true;

        ContactFilter2D filter = ContactFilter2D.noFilter;
        filter.useTriggers = true;
        int overlapCount;

        do
        {
            overlapCount = Physics2D.OverlapCircle(
                position,
                safeClearance,
                filter,
                additionalWaveOverlapBuffer);

            if (overlapCount < additionalWaveOverlapBuffer.Length)
                break;

            System.Array.Resize(
                ref additionalWaveOverlapBuffer,
                additionalWaveOverlapBuffer.Length * 2);
        }
        while (true);

        bool isClear = true;
        for (int i = 0; i < overlapCount; i++)
        {
            Collider2D overlap = additionalWaveOverlapBuffer[i];
            additionalWaveOverlapBuffer[i] = null;

            if (overlap != null && overlap.enabled && !overlap.isTrigger)
                isClear = false;
        }

        return isClear;
    }

    private void CaptureBaseSettings()
    {
        baseSpawnInterval = Mathf.Max(0.1f, spawnInterval);
        baseMaxEnemies = Mathf.Max(1, maxEnemies);
        baseHealthMultiplier = currentHealthMultiplier;
        baseSpeedMultiplier = currentSpeedMultiplier;
        initialized = true;
    }

    private void UpdateLegacyDifficulty()
    {
        if (difficultyIncreaseInterval <= 0f)
            return;

        difficultyTimer += Time.deltaTime;

        if (difficultyTimer < difficultyIncreaseInterval)
            return;

        difficultyTimer = 0f;
        legacyDifficultySteps++;
        spawnInterval = Mathf.Max(minSpawnInterval, spawnInterval * spawnRateMultiplier);
        maxEnemies = Mathf.Min(
            Mathf.Max(baseMaxEnemies, maxAliveLimit),
            maxEnemies + Mathf.Max(0, maxEnemiesIncreasePerStep)
        );
        currentHealthMultiplier = Mathf.Min(
            maxHealthMultiplier,
            currentHealthMultiplier * enemyHealthMultiplier
        );
        currentSpeedMultiplier = Mathf.Min(
            maxSpeedMultiplier,
            currentSpeedMultiplier * enemySpeedMultiplier
        );

        Debug.Log(
            $"[EnemySpawner] Legacy difficulty increased: interval {spawnInterval:F2}, " +
            $"batch {GetCurrentEnemiesPerCycle()}, max alive {maxEnemies}, " +
            $"HP x{currentHealthMultiplier:F2}, speed x{currentSpeedMultiplier:F2}."
        );
    }

    private void UpdateActivePhase()
    {
        if (spawnProfile == null || spawnProfile.Phases == null)
            return;

        EnemySpawnPhase[] phases = spawnProfile.Phases;
        int nextIndex = -1;
        float latestStartTime = float.MinValue;

        for (int i = 0; i < phases.Length; i++)
        {
            EnemySpawnPhase phase = phases[i];

            if (phase != null &&
                runTime >= phase.startTime &&
                phase.startTime >= latestStartTime)
            {
                nextIndex = i;
                latestStartTime = phase.startTime;
            }
        }

        ApplyProfilePhase(nextIndex);
    }

    private void ApplyProfilePhase(int requestedIndex)
    {
        EnemySpawnPhase[] phases = spawnProfile != null
            ? spawnProfile.Phases
            : null;

        if (phases == null || phases.Length == 0)
        {
            activePhaseIndex = -1;
            activePhase = null;
            return;
        }

        int nextIndex = Mathf.Clamp(requestedIndex, 0, phases.Length - 1);

        if (nextIndex == activePhaseIndex && activePhase != null)
            return;

        activePhaseIndex = nextIndex;
        activePhase = phases[nextIndex];
        spawnTimer = 0f;

        if (activePhase != null)
        {
            Debug.Log(
                $"[EnemySpawner] Phase {activePhaseIndex + 1}: " +
                $"interval {activePhase.spawnInterval:F2}, " +
                $"max alive {activePhase.maxAlive}."
            );
        }
    }

    private float GetCurrentSpawnInterval()
    {
        if (TutorialController.IsActive) return 6f;
        float interval = activePhase != null
            ? activePhase.spawnInterval / currentSpawnPressure
            : spawnInterval;

        interval *= runThreatSpawnIntervalMultiplier;
        float limitedInterval = Mathf.Max(minSpawnInterval, interval);
        return Mathf.Max(
            0.1f,
            limitedInterval /
            GetExternalSpawnPressureMultiplier() /
            worldAccelerationMultiplier
        );
    }

    public GameObject SpawnSpecificEnemyAround(
        GameObject enemyPrefab,
        Vector3 origin,
        float minDistance,
        float maxDistance,
        float minimumDistanceFromPlayer = 0f,
        bool countTowardSpawnLimits = true,
        float spawnClearance = 0f)
    {
        // Explicit untracked debug spawns remain available when auto-spawn is paused.
        if (!spawningEnabled && countTowardSpawnLimits) return null;

        if (enemyPrefab == null)
            return null;

        if (gameplayArea == null)
            ResolveGameplayArea();

        if (player == null)
            player = PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true);

        RemoveDestroyedEnemies();

        if (gameplayArea == null ||
            !TryGetAdditionalWaveSpawnPosition(
                origin,
                minDistance,
                maxDistance,
                minimumDistanceFromPlayer,
                spawnClearance,
                out Vector3 spawnPosition))
        {
            return null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!countTowardSpawnLimits)
            return SpawnDebugEnemyAt(enemyPrefab, spawnPosition);
#endif
        return SpawnEnemyAtInternal(
            enemyPrefab,
            spawnPosition,
            countTowardSpawnLimits,
            false
        );
    }

    private int GetCurrentMaxAlive()
    {
        if (TutorialController.IsActive) return 4;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugFixedExplorationPressure)
            return CaptureMaxAlive(Mathf.Max(1, maxEnemies));
#endif
        float effectivePressure = GetEffectiveSpawnPressure();

        if (activePhase == null)
        {
            int legacyMinimumAlive = Mathf.Max(1, maxEnemies);
            return CaptureMaxAlive(Mathf.Clamp(
                Mathf.RoundToInt(maxEnemies *
                    GetExternalSpawnPressureMultiplier()),
                legacyMinimumAlive,
                Mathf.Max(legacyMinimumAlive, maxAliveLimit)
            ));
        }

        int scaledMaxAlive = Mathf.RoundToInt(
            activePhase.maxAlive * effectivePressure
        );

        int minimumAlive = Mathf.Max(1, activePhase.maxAlive);

        int result = Mathf.Clamp(
            scaledMaxAlive,
            minimumAlive,
            Mathf.Max(minimumAlive, maxAliveLimit)
        );

        return CaptureMaxAlive(runThreatMaxAliveCap > 0
            ? Mathf.Min(result, runThreatMaxAliveCap)
            : result);
    }

    private int CaptureMaxAlive(int baseline)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!Mathf.Approximately(debugCaptureDensity, 1f))
            return Mathf.Clamp(Mathf.RoundToInt(baseline * debugCaptureDensity), 1, Mathf.Min(40, Mathf.Max(1, maxAliveLimit)));
#endif
        return baseline;
    }

    private int GetCurrentEnemiesPerCycle()
    {
        float effectivePressure = GetEffectiveSpawnPressure();
        int phaseBonus = activePhase != null
            ? Mathf.Max(0, activePhaseIndex) / Mathf.Max(1, phasesPerBatchIncrease)
            : 0;
        int pressureBonus = Mathf.FloorToInt(
            Mathf.Max(0f, effectivePressure - 1f) /
            Mathf.Max(0.01f, spawnPressurePerBatchIncrease)
        );
        int legacyBonus = activePhase == null
            ? legacyDifficultySteps / Mathf.Max(1, legacyStepsPerBatchIncrease)
            : 0;

        int calculatedBatch = Mathf.Clamp(
            baseEnemiesPerCycle + phaseBonus + pressureBonus + legacyBonus,
            1,
            Mathf.Max(1, maxEnemiesPerCycle)
        );

        return runThreatControlsPhase
            ? Mathf.Max(calculatedBatch, runThreatBatchSize)
            : calculatedBatch;
    }

    private void SpawnCycle(int maxBatch = int.MaxValue)
    {
        using var cycle = CycleProfileMarker.Auto();
        RemoveDestroyedEnemies();

        int availableSlots = GetCurrentMaxAlive() - activeEnemies.Count;
        // Formations still arrive in full, but the normal refill shares their living-enemy budget.
        foreach (var assault in assaultEnemies)
            if (assault.instance != null && assault.instance.activeInHierarchy &&
                assault.instance.TryGetComponent<EnemyHealth>(out var health) && !health.IsDead)
                availableSlots--;

        if (availableSlots <= 0)
            return;

        int spawnCount = Mathf.Min(maxBatch, Mathf.Min(TutorialController.IsActive ? 1 : GetCurrentEnemiesPerCycle(), availableSlots));

        for (int i = 0; i < spawnCount; i++)
        {
            GameObject selectedPrefab = activePhase != null
                ? SelectWeightedEnemy(activePhase)
                : SelectLegacyEnemy();

            if (selectedPrefab == null)
                break;

            SpawnEnemy(selectedPrefab);
        }
    }

    private bool AwaitingCarrier(out LevelAnomalyController world, out RunStateManager run)
    {
        world = LevelAnomalyController.Instance;
        run = RunStateManager.Instance;
        return runTime >= 6f && world != null && !world.CarrierAssigned && !TutorialController.IsActive &&
            RunFlowController.Instance != null && RunFlowController.Instance.Phase == RunPhase.NormalSector &&
            run != null && !run.IsFiringRange && run.CurrentLevel is >= 2 and <= 4 &&
            ProductionExplorationSectorController.ActiveInstance != null && run.CurrentSector?.RouteNode != null;
    }

    // Only the position of a scheduled refill can change. Keep the original point if
    // there is no clear formation slot inside the authored spawn annulus.
    private bool TryPlaceBehindAlly(GameObject prefab, ref Vector3 position)
    {
        if (!AwaitingCarrier(out _, out _) || !AnomalyCarrier.CanCarry(prefab)) return false;
        Vector2 origin = player.position;
        foreach (var existing in activeEnemies)
        {
            if (existing.movement == null || !existing.movement.isActiveAndEnabled ||
                !existing.instance.TryGetComponent<EnemyHealth>(out var ally) || ally.IsDead || ally.IsBoss) continue;
            Vector2 front = (Vector2)existing.instance.transform.position - origin;
            float distance = front.magnitude;
            if (distance < .01f) continue;
            float behind = Mathf.Max(minSpawnDistance, distance + 1.65f);
            if (behind > Mathf.Min(13f, maxSpawnDistance) || behind - distance > 2.85f) continue;
            Vector2 point = origin + front * (behind / distance);
            if (!gameplayArea.IsInsideSpawnArea(point) || !IsAdditionalWaveSpawnPositionClear(point, .55f)) continue;
            position = new Vector3(point.x, point.y, position.z);
            return true;
        }
        return false;
    }

    private void TryPromoteCarrier()
    {
        if (!AwaitingCarrier(out var world, out var run)) return;
        Vector2 origin = player.position;
        int sector = run.CurrentLevel, row = run.CurrentSector.RouteNode.Row;
        TryFrom(activeEnemies);
        if (!world.CarrierAssigned) TryFrom(assaultEnemies);

        void TryFrom(List<SpawnedEnemy> wave)
        {
            foreach (var enemy in wave)
            {
                if (enemy.movement is not EnemyChaseMovement || enemy.instance == null) continue;
                world.TryAssignCarrier(enemy.instance, sector, row, origin);
                if (world.CarrierAssigned) return;
            }
        }
    }

    private void SpawnEnemy(GameObject selectedPrefab)
    {
        if (gameplayArea == null)
            ResolveGameplayArea();

        if (gameplayArea == null ||
            !gameplayArea.TryGetSpawnPosition(
                player.position,
                minSpawnDistance,
                maxSpawnDistance,
                spawnPositionAttempts,
                out Vector3 spawnPosition))
        {
            Debug.LogWarning(
                "[EnemySpawner] No valid position exists inside the spawn area.",
                this
            );
            return;
        }

        bool paired = TryPlaceBehindAlly(selectedPrefab, ref spawnPosition);
        SpawnEnemyAt(selectedPrefab, spawnPosition);
        if (paired) TryPromoteCarrier();
    }

    private GameObject SpawnEnemyAt(
        GameObject selectedPrefab,
        Vector3 spawnPosition,
        bool countTowardSpawnLimits = true)
        => SpawnEnemyAtInternal(selectedPrefab, spawnPosition, countTowardSpawnLimits, countTowardSpawnLimits);

    private GameObject SpawnEnemyAtInternal(
        GameObject selectedPrefab,
        Vector3 spawnPosition,
        bool countTowardSpawnLimits,
        bool ordinaryShieldSpawn)
    {
        using var spawn = SpawnProfileMarker.Auto();
        GameObject enemy = Instantiate(
            selectedPrefab,
            spawnPosition,
            Quaternion.identity,
            RunStateManager.Instance?.LocalTrialRuntimeRoot
        );
        Pools.ConfigureProjectile(enemy);
        Subject42.Visuals.LiveVisualRuntime.RegisterHierarchy(enemy, selectedPrefab);
        EnemyHealth health = enemy.GetComponent<EnemyHealth>();

        if (health != null)
        {
            ConfigureEnemyFeedbackPools(health);
            float phaseHealth = activePhase != null ? activePhase.healthMultiplier : 1f;
            health.SetMaxHealthMultiplier(currentHealthMultiplier * phaseHealth);
        }

        EnemyMovement movement = enemy.GetComponent<EnemyMovement>();
        float phaseSpeed = activePhase != null ? activePhase.speedMultiplier : 1f;
        float baseEnemySpeedMultiplier = currentSpeedMultiplier * phaseSpeed;

        EnemyIdentity identity = enemy.GetComponent<EnemyIdentity>();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        AssignSpawnExperiments(enemy, countTowardSpawnLimits, ordinaryShieldSpawn);
#endif

        if (countTowardSpawnLimits)
        {
            activeEnemies.Add(new SpawnedEnemy
            {
                instance = enemy,
                sourcePrefab = selectedPrefab,
                enemyId = identity != null ? identity.EnemyId : string.Empty,
                movement = movement,
                baseSpeedMultiplier = baseEnemySpeedMultiplier
            });
        }

        if (movement != null)
            movement.SetSpeedMultiplier(
                baseEnemySpeedMultiplier * worldAccelerationMultiplier
            );

        health?.NotifySpawnConfigured();
        return enemy;
    }

    internal void PrewarmFeedback(GameObject enemyPrefab) => Pools.PrewarmFeedback(enemyPrefab);
    internal void ConfigureEnemyFeedbackPools(EnemyHealth health) => Pools.ConfigureFeedback(health);

    private void OnDestroy() => spawnPools?.Dispose();

    private GameObject SelectWeightedEnemy(EnemySpawnPhase phase)
        => SelectWeightedEnemyFromPool(phase, true);

    private GameObject SelectWeightedEnemyFromPool(EnemySpawnPhase phase, bool includeTactical)
    {
        if (phase.enemies == null || phase.enemies.Length == 0)
            return null;

        float totalWeight = 0f;
        bool Eligible(EnemySpawnEntry entry) => CanSpawn(entry) &&
            (includeTactical || !(entry.enemyPrefab.GetComponent<EnemyChaseMovement>() is { IsProductionTacticalEnemy: true }));

        for (int i = 0; i < phase.enemies.Length; i++)
        {
            EnemySpawnEntry entry = phase.enemies[i];

            if (Eligible(entry))
                totalWeight += EffectiveWeight(entry);
        }

        if (totalWeight <= 0f)
            return null;

        float roll = Random.value * totalWeight;

        for (int i = 0; i < phase.enemies.Length; i++)
        {
            EnemySpawnEntry entry = phase.enemies[i];

            if (!Eligible(entry))
                continue;

            roll -= EffectiveWeight(entry);

            if (roll <= 0f)
                return entry.enemyPrefab;
        }

        return null;
    }

    private static float EffectiveWeight(EnemySpawnEntry entry) => entry.weight * (RunStateManager.Instance?.CurrentConfig.EnemyWeight(entry.enemyPrefab) ?? 1f);

    private bool CanSpawn(EnemySpawnEntry entry)
    {
        if (entry == null || entry.enemyPrefab == null || EffectiveWeight(entry) <= 0f)
            return false;

        if (currentRunLevel < Mathf.Max(1, entry.minimumRunLevel))
            return false;

        if (entry.maxAliveOfType <= 0)
            return true;

        int minimumTypeLimit = Mathf.Max(1, entry.maxAliveOfType);

        if (entry.useExactAliveLimit)
            return CountAlive(entry) < minimumTypeLimit;

        float effectivePressure = GetEffectiveSpawnPressure();
        int scaledTypeLimit = Mathf.Clamp(
            Mathf.RoundToInt(entry.maxAliveOfType * effectivePressure),
            minimumTypeLimit,
            Mathf.Max(minimumTypeLimit, maxAliveLimit)
        );

        return CountAlive(entry) < scaledTypeLimit;
    }

    private float GetEffectiveSpawnPressure()
    {
        return currentSpawnPressure * GetExternalSpawnPressureMultiplier();
    }

    private float GetExternalSpawnPressureMultiplier()
    {
        return worldRuleSpawnPressureMultiplier *
            worldEventSpawnPressureMultiplier;
    }

    private int CountAlive(EnemySpawnEntry entry)
    {
        int count = 0;
        EnemyIdentity prefabIdentity =
            entry.enemyPrefab.GetComponent<EnemyIdentity>();
        string targetEnemyId = prefabIdentity != null
            ? prefabIdentity.EnemyId
            : string.Empty;
        bool useIdentity = !string.IsNullOrWhiteSpace(targetEnemyId);

        for (int i = 0; i < activeEnemies.Count; i++)
        {
            SpawnedEnemy activeEnemy = activeEnemies[i];

            if (activeEnemy.instance != null &&
                (useIdentity
                    ? activeEnemy.enemyId == targetEnemyId
                    : activeEnemy.sourcePrefab == entry.enemyPrefab))
            {
                count++;
            }
        }

        return count;
    }

    private void RemoveDestroyedEnemies()
    {
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            if (activeEnemies[i].instance == null)
                activeEnemies.RemoveAt(i);
        }
    }

    private void RefreshActiveEnemySpeeds()
    {
        RefreshAssaultEnemySpeeds();
        RemoveDestroyedEnemies();

        for (int i = 0; i < activeEnemies.Count; i++)
        {
            SpawnedEnemy enemy = activeEnemies[i];

            if (enemy.movement != null)
            {
                enemy.movement.SetSpeedMultiplier(
                    enemy.baseSpeedMultiplier * worldAccelerationMultiplier
                );
            }
        }
    }

    private GameObject SelectLegacyEnemy()
    {
        GameObject[] available = GetLegacyAvailableEnemies();

        if (available == null || available.Length == 0)
            return null;

        return available[Random.Range(0, available.Length)];
    }

    private GameObject[] GetLegacyAvailableEnemies()
    {
        GameObject[] result = enemyPrefabs;

        if (spawnStages == null)
            return result;

        for (int i = 0; i < spawnStages.Length; i++)
        {
            if (runTime >= spawnStages[i].startTime)
                result = spawnStages[i].enemyPrefabs;
        }

        return result;
    }

    private void ResolveGameplayArea()
    {
        if (gameplayArea == null)
            gameplayArea = GameplayAreaService.Instance;
    }
}
