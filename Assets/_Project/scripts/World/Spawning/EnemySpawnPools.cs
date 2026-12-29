using System.Collections.Generic;
using UnityEngine;

// A single sector owns all feedback and projectile instances, including the Guardian's.
internal sealed class EnemySpawnPools : System.IDisposable
{
    private readonly MonoBehaviour owner;
    private readonly int projectilePrewarmPerPrefab, projectilePoolMaximum;
    private readonly int feedbackPrewarmPerPrefab, feedbackPoolMaximum;
    private readonly Dictionary<GameObject, SimplePrefabPool>
        enemyProjectilePools = new();
    private readonly Dictionary<GameObject, SimplePrefabPool>
        enemyFeedbackPools = new();

    internal EnemySpawnPools(MonoBehaviour owner, int projectileWarm, int projectileMax,
        int feedbackWarm, int feedbackMax)
    {
        this.owner = owner;
        projectilePrewarmPerPrefab = projectileWarm;
        projectilePoolMaximum = projectileMax;
        feedbackPrewarmPerPrefab = feedbackWarm;
        feedbackPoolMaximum = feedbackMax;
    }

    internal void ConfigureProjectile(GameObject enemy)
    {
        EnemyShooterMovement shooter =
            enemy.GetComponent<EnemyShooterMovement>();
        if (shooter != null)
        {
            shooter.SetProjectilePool(
                GetEnemyProjectilePool(shooter.ProjectilePrefab));
        }

        TurretEnemyBehaviour turret =
            enemy.GetComponent<TurretEnemyBehaviour>();
        if (turret != null)
        {
            turret.SetProjectilePool(
                GetEnemyProjectilePool(turret.ProjectilePrefab));
        }
    }

    private SimplePrefabPool GetEnemyProjectilePool(GameObject projectile)
    {
        if (projectile == null)
            return null;

        if (enemyProjectilePools.TryGetValue(
                projectile,
                out SimplePrefabPool existing))
        {
            return existing;
        }

        SimplePrefabPool created = new(
            owner,
            projectile,
            projectilePrewarmPerPrefab,
            projectilePoolMaximum);
        enemyProjectilePools.Add(projectile, created);
        return created;
    }

    // The final guardian has its own spawn path, but shares hit effects with waves.
    internal void ConfigureFeedback(EnemyHealth health)
    {
        var presentation = health.GetComponent<EnemyHealthPresentation>();
        if (presentation == null) return;
        PrepareFeedback(presentation, prewarmOnly: false);
    }

    private void PrepareFeedback(EnemyHealthPresentation presentation, bool prewarmOnly)
    {
        var popupPool = GetEnemyFeedbackPool(presentation.DamagePopupPrefab);
        var hitPool = GetEnemyFeedbackPool(presentation.BloodHitPrefab);
        // A unique boss death effect only needs a single instance per sector.
        var deathPool = GetEnemyFeedbackPool(presentation.DeathFxPrefab,
            presentation.IsBoss ? 1 : feedbackPrewarmPerPrefab);
        if (!prewarmOnly) presentation.SetFeedbackPools(popupPool, hitPool, deathPool);
    }

    private SimplePrefabPool GetEnemyFeedbackPool(GameObject prefab, int? warm = null)
    {
        if (prefab == null)
            return null;

        if (enemyFeedbackPools.TryGetValue(
                prefab,
                out SimplePrefabPool existing))
        {
            return existing;
        }

        SimplePrefabPool created = new(
            owner,
            prefab,
            warm ?? feedbackPrewarmPerPrefab,
            feedbackPoolMaximum);
        enemyFeedbackPools.Add(prefab, created);
        return created;
    }

    internal void Prewarm(GameObject[] prefabs)
    {
        if (prefabs == null)
            return;

        for (int i = 0; i < prefabs.Length; i++)
            PrewarmProjectilePool(prefabs[i]);
    }

    internal void Prewarm(EnemySpawnProfile profile)
    {
        EnemySpawnPhase[] phases = profile != null ? profile.Phases : null;
        if (phases == null)
            return;

        for (int phaseIndex = 0; phaseIndex < phases.Length; phaseIndex++)
        {
            EnemySpawnEntry[] entries = phases[phaseIndex]?.enemies;
            if (entries == null)
                continue;

            for (int entryIndex = 0;
                 entryIndex < entries.Length;
                 entryIndex++)
            {
                PrewarmProjectilePool(entries[entryIndex]?.enemyPrefab);
            }
        }
    }

    private void PrewarmProjectilePool(GameObject enemyPrefab)
    {
        if (enemyPrefab == null)
            return;

        EnemyShooterMovement shooter =
            enemyPrefab.GetComponent<EnemyShooterMovement>();
        if (shooter != null)
            GetEnemyProjectilePool(shooter.ProjectilePrefab);

        TurretEnemyBehaviour turret =
            enemyPrefab.GetComponent<TurretEnemyBehaviour>();
        if (turret != null)
            GetEnemyProjectilePool(turret.ProjectilePrefab);

        PrewarmFeedback(enemyPrefab);
    }

    internal void PrewarmFeedback(GameObject enemyPrefab)
    {
        if (enemyPrefab == null) return;
        EnemyHealthPresentation presentation = enemyPrefab.GetComponent<EnemyHealthPresentation>();
        if (presentation != null) PrepareFeedback(presentation, prewarmOnly: true);
    }

    public void Dispose()
    {
        foreach (SimplePrefabPool projectilePool in
                 enemyProjectilePools.Values)
        {
            projectilePool.Dispose();
        }

        enemyProjectilePools.Clear();

        foreach (SimplePrefabPool feedbackPool in enemyFeedbackPools.Values)
            feedbackPool.Dispose();

        enemyFeedbackPools.Clear();
    }
}
