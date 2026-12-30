using System.Collections.Generic;
using UnityEngine;

// A mobile field belongs to an ordinary enemy, not to the map's permanent anomaly sites.
// All receivers sample the same circle. No trigger colliders are added to the enemy hierarchy.
[DisallowMultipleComponent]
public sealed class AnomalyCarrier : MonoBehaviour
{
    public enum Field { Stasis, Berserk, Jammer }
    public const float Radius = 2.4f;
    private const float Warmup = .75f;
    public Field Kind { get; private set; }
    public Vector2 Center => transform.position;
    public bool Active => isActiveAndEnabled && age >= Warmup && owner != null &&
        owner.isActiveAndEnabled && !owner.IsDead;
    private EnemyHealth owner;
    private LocalAnomalyData settings;
    private float age;
    private AnomalyCarrierView view;

    internal static AnomalyCarrier TryCreate(GameObject enemy, int sector, LocalAnomalyData[] definitions)
    {
        if (sector < 2 || sector > 4 || enemy == null ||
            !enemy.TryGetComponent<EnemyChaseMovement>(out var chase) || !chase.isActiveAndEnabled ||
            chase.IsProductionTacticalEnemy || enemy.TryGetComponent<EnemyDirectionalShield>(out _) ||
            enemy.TryGetComponent<CarrierEscapeBehaviour>(out _) || enemy.TryGetComponent<AnomalyCarrier>(out _) ||
            !enemy.TryGetComponent<EnemyHealth>(out var health) || health.IsDead || health.IsBoss) return null;

        var kind = sector == 2 ? Field.Stasis : sector == 3 ? Field.Berserk : Field.Jammer;
        LocalAnomalyData data = null;
        if (kind != Field.Jammer)
        {
            var type = kind == Field.Stasis ? LocalAnomalyType.Stasis : LocalAnomalyType.Berserk;
            if (definitions == null) return null;
            foreach (var candidate in definitions)
                if (candidate != null && candidate.AnomalyType == type) { data = candidate; break; }
            if (data == null) return null;
        }
        var carrier = enemy.AddComponent<AnomalyCarrier>();
        carrier.Kind = kind;
        carrier.settings = data;
        carrier.owner = health;
        health.OnDied += carrier.OnDeath;
        carrier.view = new AnomalyCarrierView(kind, carrier.Center);
        return carrier;
    }

    private void LateUpdate()
    {
        if (owner == null || !owner.isActiveAndEnabled || owner.IsDead) { Retire(); return; }
        age += Time.deltaTime;
        view.Draw(Center, Mathf.Clamp01(age / Warmup));
    }

    private void OnDeath(EnemyHealth _) => Retire();
    internal void Retire() => enabled = false;

    private void OnDisable()
    {
        if (owner != null) owner.OnDied -= OnDeath;
        view?.Dispose();
        view = null;
        owner = null;
    }

    private bool Covers(Vector2 position) => (position - Center).sqrMagnitude <= Radius * Radius;
    private static AnomalyCarrier At(Field kind, Vector2 position)
    {
        var controller = LevelAnomalyController.Instance;
        var field = controller != null ? controller.Carrier : null;
        return field != null && field.Kind == kind && field.Active && field.Covers(position) ? field : null;
    }

    public static bool BlocksShot(Vector2 origin) => At(Field.Jammer, origin) != null;

    internal static float FireRate(Vector2 origin)
    {
        var field = At(Field.Berserk, origin);
        return field != null ? field.settings.BerserkFireRateMultiplier : 1f;
    }

    internal static float PlayerSpeed(Vector2 position)
    {
        var field = At(Field.Stasis, position);
        if (field == null || LevelAnomalyController.Instance.FindOrbitZone(position) is StasisZone or BerserkZone)
            return 1f;
        float effect = RunStateManager.Instance?.AnomalyModifiers.StasisPlayerEffectMultiplier ?? 1f;
        return Mathf.Lerp(1f, field.settings.PlayerSpeedMultiplier, effect);
    }

    internal static float EnemySpeed(Transform receiver)
    {
        var controller = LevelAnomalyController.Instance;
        var field = controller != null ? controller.Carrier : null;
        if (field == null || field.Kind == Field.Jammer || !field.Active || field.transform == receiver)
            return 1f;
        Vector2 position = receiver.position;
        if (!field.Covers(position) || controller.FindOrbitZone(position) is StasisZone or BerserkZone) return 1f;
        return field.settings.EnemySpeedMultiplier;
    }

    internal float ProjectileScale(Vector2 position) =>
        Kind == Field.Stasis && Active && Covers(position) ? settings.ProjectileSpeedMultiplier : 1f;

    // Add both intersections, even if the whole field lies between two simulation ticks.
    internal void AddStasisCuts(List<float> cuts, Vector2 from, Vector2 unitDirection, float distance)
    {
        if (Kind != Field.Stasis || !Active) return;
        Vector2 delta = Center - from;
        float along = Vector2.Dot(delta, unitDirection);
        float chordSquared = Radius * Radius - (delta.sqrMagnitude - along * along);
        if (chordSquared <= 0f) return;
        float half = Mathf.Sqrt(chordSquared);
        float enter = Mathf.Max(0f, along - half), exit = Mathf.Min(distance, along + half);
        if (enter >= exit) return;
        cuts.Add(enter);
        cuts.Add(exit);
    }
}
