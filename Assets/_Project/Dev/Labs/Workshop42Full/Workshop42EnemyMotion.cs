#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace Subject42.DebugLabs
{
    // Prefab variants own the artwork. Movement still owns facing, combat timing
    // and every transform carrying a collider.
    [DisallowMultipleComponent]
    public sealed class Workshop42EnemyMotion : MonoBehaviour
    {
        [SerializeField] private Sprite strike;
        [SerializeField] private AnimationClip fall;
        [SerializeField] private Transform prop;
        [SerializeField] private Animator legRig;
        [SerializeField, Min(0f)] private float stride;

        private EnemyHealth health;
        private EnemyHealthPresentation presentation;
        private EnemyChaseMovement chase;
        private EnemyCollisionHandler contact;
        private EnemyShooterMovement shooter;
        private EnemyBomberMovement bomber;
        private SpriteRenderer body;
        private Transform art;
        private Vector3 origin, scale, propOrigin;
        private Quaternion propRotation;
        private int fallState;
        private Vector2 hitDirection, attackDirection;
        private float hitAt, attackAt, hitStrength, charge;
        private Sprite walking;
        private bool walkingStarted, displaced;

        private void Awake()
        {
            health = GetComponent<EnemyHealth>();
            presentation = GetComponent<EnemyHealthPresentation>();
            body = GetComponent<EnemyWhiteFlash>().TargetRenderer;
            TryGetComponent(out chase);
            TryGetComponent(out shooter);
            TryGetComponent(out bomber);
            if (chase) contact = GetComponent<EnemyCollisionHandler>();
            fallState = Animator.StringToHash("Base Layer." + fall.name);
            art = body.transform;
            origin = art.localPosition;
            scale = art.localScale;
            if (prop) prop.GetLocalPositionAndRotation(out propOrigin, out propRotation);
        }

        private void OnEnable()
        {
            hitAt = attackAt = float.NegativeInfinity;
            charge = 0f;
            walkingStarted = false;
            if (contact) contact.ContactHit += Attack;
            if (shooter) shooter.ShotFired += Attack;
            health.HitFeedback += Hit;
            presentation.DeathEffectStarted += Fall;
        }

        private void OnDisable()
        {
            if (contact) contact.ContactHit -= Attack;
            if (shooter) shooter.ShotFired -= Attack;
            health.HitFeedback -= Hit;
            presentation.DeathEffectStarted -= Fall;
            if (displaced && art) RestorePose();
            walking = null;
            if (prop) prop.SetLocalPositionAndRotation(propOrigin, propRotation);
            if (legRig) legRig.speed = 1f;
        }

        private void Hit(float damage, Vector2 point, bool critical)
        {
            if (damage <= 0f || health.CurrentHealth <= 0f) return;
            // Pellets delivered together produce a single bounded recoil.
            if (hitAt != Time.time) hitStrength = 0f;
            hitAt = Time.time;
            hitStrength = Mathf.Max(hitStrength, critical ? 1.25f : 1f);
            Vector2 away = (Vector2)health.transform.position - point;
            hitDirection = away.sqrMagnitude > .001f ? away.normalized :
                new Vector2(Mathf.Sign(art.lossyScale.x), 0);
        }

        private void Attack(Vector2 direction)
        {
            attackAt = Time.time;
            attackDirection = direction;
        }

        private void Fall(ParticleSystem burst)
        {
            // The pooled burst outlives the enemy. Its child has no physics or bright eye layer.
            var animator = burst.GetComponentInChildren<Animator>();
            if (!animator) return; // A non-spawner kill can use the original effect prefab.
            var renderer = animator.GetComponent<SpriteRenderer>();
            float facing = Mathf.Sign(art.lossyScale.x);
            var size = art.parent.lossyScale;
            // Spider sprites are centred on the enemy. Humanoids pivot at their feet.
            animator.transform.localPosition = legRig ? Vector3.down * .54f : Vector3.zero;
            if (legRig)
            {
                renderer.color = new Color(.46f, .52f, .62f);
                animator.transform.localScale = new Vector3(.9f * facing, .9f, 1f);
            }
            else
            {
                renderer.color = body.color;
                animator.transform.localScale = new Vector3(facing * Mathf.Abs(size.x * scale.x),
                    Mathf.Abs(size.y * scale.y), 1f);
            }
            animator.Play(fallState, 0, 0f);
        }

        private void Walk()
        {
            if (!walkingStarted && legRig.isInitialized)
            {
                // Offset identical siblings without advancing gameplay's random stream.
                float phase = (unchecked((uint)legRig.GetInstanceID() * 2654435761u) >> 16) / 65536f;
                legRig.Play(0, 0, phase);
                walkingStarted = true;
            }
            // A carrier switches from chasing to its own escape movement.
            if (!chase.isActiveAndEnabled) legRig.speed = 1f;
            else legRig.speed = chase.RestingAfterContact || EnemyDebugAiFreeze.IsFrozen
                ? 0f : Mathf.Min(2.9f, chase.LocomotionSpeed * stride);
        }

        private void RestorePose()
        {
            if (body.sprite == strike && walking) body.sprite = walking;
            art.localPosition = origin;
            art.localScale = new Vector3(Mathf.Sign(art.localScale.x) * Mathf.Abs(scale.x), scale.y, scale.z);
            displaced = false;
        }

        private void LateUpdate()
        {
            if (Time.deltaTime <= 0f) return;
            if (legRig) Walk();
            float hit = Mathf.Clamp01(1f - (Time.time - hitAt) / .16f);
            float thrust = Mathf.Clamp01(1f - (Time.time - attackAt) / .21f);
            float compression = 0f;
            bool extend = false;
            if (chase)
            {
                extend = thrust > .47f;
                switch (chase.CurrentRamPhase)
                {
                    case EnemyChaseMovement.RamPhase.Preparing:
                        compression = .06f + .15f * chase.RamPreparation;
                        break;
                    case EnemyChaseMovement.RamPhase.Charging:
                        extend = true;
                        compression = .09f;
                        break;
                    case EnemyChaseMovement.RamPhase.Recovering:
                        compression = .17f;
                        break;
                }
            }
            else if (shooter)
            {
                // The art faces left and is mirrored by movement. Pivot at the grip,
                // not at the feet. FirePoint stays on the unanimated gameplay root.
                Vector2 aim = thrust > 0f ? attackDirection : shooter.AimDirection;
                float angle = Mathf.Atan2(-aim.y, Mathf.Abs(aim.x)) * Mathf.Rad2Deg;
                var rotation = Quaternion.Euler(0, 0, Mathf.Clamp(angle, -60f, 60f) + 10f * thrust);
                var grip = new Vector3(-.06f, .38f);
                prop.SetLocalPositionAndRotation(grip + rotation * (propOrigin - grip + Vector3.right * (.17f * thrust)), rotation * propRotation);
            }
            else if (bomber)
            {
                charge = Mathf.MoveTowards(charge, bomber.PreparingExplosion ? 1f : 0f, 5f * Time.deltaTime);
                prop.localPosition = propOrigin + new Vector3(-.04f, .13f) * charge;
                compression = .14f * charge;
            }

            if (hit == 0f && thrust == 0f && compression == 0f)
            {
                if (displaced) RestorePose();
                return;
            }
            if (strike)
            {
                if (body.sprite != strike) walking = body.sprite;
                body.sprite = extend ? strike : walking;
            }
            float recoil = hit * hitStrength;
            Vector2 offset = hitDirection * (.11f * recoil) +
                attackDirection * ((shooter ? -.06f : .14f) * thrust);
            compression += .13f * recoil + (legRig ? -.16f : .055f) * thrust;
            float sx = Mathf.Sign(art.localScale.x) * Mathf.Abs(scale.x);
            art.localScale = new Vector3(sx * (1f + .35f * compression), scale.y * (1f - compression), scale.z);
            // The spider pivot sits below the feet. Keep the centre on the collider.
            if (legRig) offset.y -= origin.y * compression;
            art.localPosition = origin + art.parent.InverseTransformVector(offset);
            displaced = true;
        }
    }
}
#endif
