using UnityEngine;

public class EnemyCollisionHandler : MonoBehaviour
{
    [Header("Combat Settings")]
    public int damage = 15;
    public float damageCooldown = 1f;

    private float lastDamageTime;
    private EnemyMovement movement;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal event System.Action<Vector2> ContactHit;
#endif

    private void Awake()
    {
        movement = GetComponent<EnemyMovement>();
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (CanAttemptDamage() && collision.CompareTag("Player"))
            TryDamagePlayer(collision.GetComponent<PlayerHealth>());
    }

    private void OnTriggerStay2D(Collider2D collision)
    {
        if (CanAttemptDamage() && collision.CompareTag("Player"))
            TryDamagePlayer(collision.GetComponent<PlayerHealth>());
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (CanAttemptDamage() &&
            collision.collider.CompareTag("Player"))
        {
            TryDamagePlayer(collision.gameObject.GetComponent<PlayerHealth>());
        }
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (CanAttemptDamage() &&
            collision.collider.CompareTag("Player"))
        {
            TryDamagePlayer(collision.gameObject.GetComponent<PlayerHealth>());
        }
    }

    private bool CanAttemptDamage()
    {
        var chase = movement as EnemyChaseMovement;
        return (chase == null || chase.CanDealContactDamage) &&
            Time.time >= lastDamageTime + damageCooldown * (chase != null ? chase.AttackRecoveryMultiplier : 1f);
    }

    private void TryDamagePlayer(PlayerHealth playerHealth)
    {
        if (playerHealth == null)
            return;

        if (!CanAttemptDamage())
            return;

        Vector2 hitDirection = playerHealth.transform.position - transform.position;

        bool damageApplied = playerHealth.TakeDamage(damage, hitDirection);

        if (damageApplied)
        {
            if (movement != null)
                movement.StopAfterHit();
        }

        lastDamageTime = Time.time;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (damageApplied) ContactHit?.Invoke(hitDirection.normalized);
#endif
    }
}
