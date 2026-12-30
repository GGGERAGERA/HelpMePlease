using UnityEngine;

// A support enemy buffs its neighbours only. Membership is sampled at the instant
// of movement or impact, so death and boundary crossings need no state rollback.
[DisallowMultipleComponent]
public sealed class AnomalyCarrier : MonoBehaviour
{
    public enum Field { Haste, Guard }
    public const float Radius = 3.4f;
    internal const float IncomingDamage = .65f;
    private const float Speed = 1.35f;
    private const float Warmup = .75f;
    public Field Kind { get; private set; }
    public Vector2 Center => transform.position;
    public bool Active => isActiveAndEnabled && age >= Warmup && owner != null &&
        owner.isActiveAndEnabled && !owner.IsDead;
    private EnemyHealth owner;
    private float age;
    private AnomalyCarrierView view;

    internal static bool CanCarry(GameObject enemy) =>
        enemy != null && enemy.TryGetComponent<EnemyChaseMovement>(out var chase) && chase.enabled &&
        !chase.IsProductionTacticalEnemy && !chase.HasAssaultDestination &&
        !enemy.TryGetComponent<EnemyDirectionalShield>(out _) &&
        !enemy.TryGetComponent<CarrierEscapeBehaviour>(out _) && !enemy.TryGetComponent<AnomalyCarrier>(out _) &&
        enemy.TryGetComponent<EnemyHealth>(out var health) && health.enabled && !health.IsDead && !health.IsBoss;

    internal static AnomalyCarrier TryCreate(GameObject enemy, int sector, int row, Vector2 player)
    {
        if (sector < 2 || sector > 4 || enemy == null || !enemy.activeInHierarchy) return null;
        Vector2 center = enemy.transform.position;
        float rangeSquared = (center - player).sqrMagnitude;
        if (rangeSquared < 2f * 2f || rangeSquared > 13f * 13f || !CanCarry(enemy)) return null;
        var health = enemy.GetComponent<EnemyHealth>();

        var kind = sector == 2 || (sector == 4 && row % 2 == 0) ? Field.Haste : Field.Guard;
        if (!HasEscort(health, center, player, rangeSquared, kind)) return null;

        var carrier = enemy.AddComponent<AnomalyCarrier>();
        carrier.Kind = kind;
        carrier.owner = health;
        health.OnDied += carrier.OnDeath;
        carrier.view = new AnomalyCarrierView(kind, center);
        return carrier;
    }

    private static bool HasEscort(EnemyHealth host, Vector2 center, Vector2 player, float distanceSquared, Field kind)
    {
        // Start behind a living ally, with some room for motion during the tell.
        var enemies = EnemyHealth.GetActiveEnumerator();
        while (enemies.MoveNext())
        {
            var ally = enemies.Current;
            if (!CanReceive(ally, host, center, kind)) continue;
            Vector2 point = ally.transform.position;
            if ((point - player).sqrMagnitude < distanceSquared &&
                (point - center).sqrMagnitude < (Radius - .35f) * (Radius - .35f)) return true;
        }
        return false;
    }

    private static bool CanReceive(EnemyHealth ally, EnemyHealth host, Vector2 center, Field kind)
    {
        if (ally == null || ally == host || ally.IsDead || ally.IsBoss || !ally.isActiveAndEnabled ||
            ((Vector2)ally.transform.position - center).sqrMagnitude > Radius * Radius) return false;
        return kind == Field.Guard || (ally.TryGetComponent<EnemyMovement>(out var movement) && movement.isActiveAndEnabled);
    }

    public bool Affects(EnemyHealth ally) => Active && CanReceive(ally, owner, Center, Kind);

    internal static bool IsGuarded(EnemyHealth ally)
    {
        var controller = LevelAnomalyController.Instance;
        var field = controller != null ? controller.Carrier : null;
        return field != null && field.Kind == Field.Guard && field.Affects(ally);
    }

    internal static float EnemySpeed(Transform receiver)
    {
        var controller = LevelAnomalyController.Instance;
        var field = controller != null ? controller.Carrier : null;
        if (field == null || field.Kind != Field.Haste || !field.Active || receiver == field.transform ||
            ((Vector2)receiver.position - field.Center).sqrMagnitude > Radius * Radius) return 1f;
        return receiver.TryGetComponent<EnemyHealth>(out var health) && !health.IsBoss &&
            !health.IsDead && health.isActiveAndEnabled ? Speed : 1f;
    }

    private void LateUpdate()
    {
        if (owner == null || !owner.isActiveAndEnabled || owner.IsDead) { Retire(); return; }
        age += Time.deltaTime;
        view.Draw(Center, Mathf.Clamp01(age / Warmup));
        view.ShowRecipients(this);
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
}
