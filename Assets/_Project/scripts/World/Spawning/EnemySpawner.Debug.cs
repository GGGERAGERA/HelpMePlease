#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;

public partial class EnemySpawner
{
    public enum DebugEnemyArchetype
    {
        Basic,
        Elite,
        Shooter,
        Bomber,
        Eyes,
        Turret
    }

    internal IEnumerable<GameObject> DebugEnemyPrefabs()
    {
        yield return debugBasicPrefab;
        yield return debugElitePrefab;
        yield return debugShooterPrefab;
        if (enemyPrefabs != null)
            foreach (var prefab in enemyPrefabs)
                yield return prefab;
        if (spawnStages != null)
            foreach (var stage in spawnStages)
                if (stage?.enemyPrefabs != null)
                    foreach (var prefab in stage.enemyPrefabs)
                        yield return prefab;
    }

    public GameObject FindDebugEnemyPrefab(DebugEnemyArchetype archetype)
    {
        GameObject catalogPrefab = archetype switch
        {
            DebugEnemyArchetype.Basic => debugBasicPrefab,
            DebugEnemyArchetype.Elite => debugElitePrefab,
            DebugEnemyArchetype.Shooter => debugShooterPrefab,
            _ => null
        };
        if (archetype == DebugEnemyArchetype.Basic ||
            archetype == DebugEnemyArchetype.Elite ||
            archetype == DebugEnemyArchetype.Shooter)
        {
            return catalogPrefab;
        }

        GameObject match = FindDebugEnemyPrefab(enemyPrefabs, archetype);
        if (match != null)
            return match;

        if (spawnStages != null)
        {
            for (int i = 0; i < spawnStages.Length; i++)
            {
                match = FindDebugEnemyPrefab(
                    spawnStages[i]?.enemyPrefabs,
                    archetype
                );
                if (match != null)
                    return match;
            }
        }

        EnemySpawnPhase[] phases = spawnProfile != null
            ? spawnProfile.Phases
            : null;
        if (phases == null)
            return null;

        for (int i = 0; i < phases.Length; i++)
        {
            EnemySpawnEntry[] entries = phases[i]?.enemies;
            if (entries == null)
                continue;

            for (int j = 0; j < entries.Length; j++)
            {
                GameObject prefab = entries[j]?.enemyPrefab;
                if (MatchesDebugArchetype(prefab, archetype))
                    return prefab;
            }
        }

        return null;
    }

    private static GameObject FindDebugEnemyPrefab(
        GameObject[] prefabs,
        DebugEnemyArchetype archetype)
    {
        if (prefabs == null)
            return null;

        for (int i = 0; i < prefabs.Length; i++)
        {
            if (MatchesDebugArchetype(prefabs[i], archetype))
                return prefabs[i];
        }

        return null;
    }

    private static bool MatchesDebugArchetype(
        GameObject prefab,
        DebugEnemyArchetype archetype)
    {
        if (prefab == null)
            return false;
        if (prefab.GetComponent<EnemyChaseMovement>() is { IsProductionTacticalEnemy: true })
            return false;

        bool shooter = prefab.GetComponent<EnemyShooterMovement>() != null;
        bool bomber = prefab.GetComponent<EnemyBomberMovement>() != null;
        bool eyes = prefab.GetComponent<EyesEnemyBehaviour>() != null;
        bool turret = prefab.GetComponent<TurretEnemyBehaviour>() != null;
        EnemyIdentity identity = prefab.GetComponent<EnemyIdentity>();
        bool elite = identity != null &&
            !string.IsNullOrWhiteSpace(identity.EnemyId) &&
            identity.EnemyId.StartsWith(
                "Elite_", System.StringComparison.OrdinalIgnoreCase);

        return archetype switch
        {
            DebugEnemyArchetype.Shooter => shooter,
            DebugEnemyArchetype.Elite => elite,
            DebugEnemyArchetype.Bomber => bomber,
            DebugEnemyArchetype.Eyes => eyes,
            DebugEnemyArchetype.Turret => turret,
            _ => !elite && !shooter && !bomber && !eyes && !turret
        };
    }

    public GameObject SpawnDebugEnemyAt(GameObject prefab, Vector3 position)
    {
        if (prefab == null || !IsFinite(position))
            return null;

        // Intentionally bypasses SpawnCycle, maxAlive and wave gates while
        // reusing the single production initialization path.
        return SpawnEnemyAt(prefab, position, false);
    }

    private static bool IsFinite(Vector3 value) =>
        !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
        !float.IsNaN(value.z) && !float.IsInfinity(value.z);

    public void ConfigureDebugExplorationPressure(
        GameObject[] prefabs,
        float interval,
        int maxAlive,
        int batchSize,
        float minimumSpawnDistance = 8f,
        float maximumSpawnDistance = 16f)
    {
        spawnProfile = null;
        activePhase = null;
        activePhaseIndex = -1;
        enemyPrefabs = prefabs ?? System.Array.Empty<GameObject>();
        spawnInterval = Mathf.Max(0.1f, interval);
        maxEnemies = Mathf.Max(1, maxAlive);
        baseEnemiesPerCycle = Mathf.Max(1, batchSize);
        maxEnemiesPerCycle = Mathf.Max(maxEnemiesPerCycle, batchSize);
        minSpawnDistance = Mathf.Max(1f, minimumSpawnDistance);
        maxSpawnDistance = Mathf.Max(
            minSpawnDistance,
            maximumSpawnDistance
        );
        currentHealthMultiplier = 1f;
        currentSpeedMultiplier = 1f;
        currentSpawnPressure = 1f;
        worldRuleSpawnPressureMultiplier = 1f;
        legacyDifficultySteps = 0;
        difficultyTimer = 0f;
        spawnTimer = 0f;
        debugFixedExplorationPressure = true;
        spawningEnabled = true;
    }

    public void StopDebugExplorationPressure()
    {
        debugFixedExplorationPressure = false;
        worldEventSpawnPressureMultiplier = 1f;
        spawningEnabled = false;
    }

    public void ClearDebugSpawnedEnemies()
    {
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            GameObject instance = activeEnemies[i].instance;
            if (instance != null)
                Destroy(instance);
        }

        activeEnemies.Clear();
    }

    private float debugCaptureDensity = 1f;
    public float DebugCaptureDensity => debugCaptureDensity;
    public int DebugCaptureMaxAlive => GetCurrentMaxAlive();
    public float DebugCaptureRefillInterval => GetCurrentSpawnInterval() / debugCaptureDensity;
    public int DebugCaptureAliveCount { get { RemoveDestroyedEnemies(); return activeEnemies.Count; } }

    public void DebugSetCaptureDensity(float value)
    {
        if (!float.IsFinite(value)) return;
        debugCaptureDensity = Mathf.Clamp(value, .5f, 2f);
        RemoveDestroyedEnemies();
        // Trim only tracked ordinary spawns, without damage, kills or rewards.
        int cap = GetCurrentMaxAlive();
        for (int i = activeEnemies.Count - 1; i >= cap; i--)
        {
            var instance = activeEnemies[i].instance;
            if (instance != null) { instance.SetActive(false); Destroy(instance); }
            activeEnemies.RemoveAt(i);
        }
    }

    public void DebugFillCaptureEnemies()
    {
        if (!spawningEnabled || TutorialController.IsActive || IsAssaultBreathing) return;
        int budget = Mathf.Min(10, GetCurrentMaxAlive() - DebugCaptureAliveCount);
        while (budget > 0)
        {
            int before = activeEnemies.Count;
            SpawnCycle(budget);
            int added = activeEnemies.Count - before;
            if (added <= 0) break;
            budget -= added;
        }
    }
}
#endif
