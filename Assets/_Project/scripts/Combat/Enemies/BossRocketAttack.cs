using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyChaseMovement), typeof(EnemyHealth))]
public sealed class BossRocketAttack : MonoBehaviour
{
    public enum AttackState { Chasing, PreparingAttack, Firing, BetweenShots, Recovering }

    [Header("Cycle (seconds)")]
    [Min(0.1f)] public float AttackCooldown = 6f;
    [Range(1, 5)] public int ShotsPerBurst = 1;
    [Min(0f)] public float DelayBetweenShots = 0.15f;
    [Min(0f)] public float PreAttackDuration = 0.75f;
    [Tooltip("Stationary pause before PAttack.")]
    [Min(0f)] public float StopDuration = 0.15f;
    [Header("Independent rocket flight (seconds)")]
    [Min(0.01f)] public float RocketFallDelayMin = 0.4f;
    [Min(0.01f)] public float RocketFallDelayMax = 2f;
    [Min(0.05f)] public float RocketFallDuration = 0.4f;
    [Min(0f)] public float RecoveryDuration = 0.55f;
    [Header("Rocket")]
    [Min(1f)] public float RocketSpawnHeight = 14f;
    [Min(0.1f)] public float ExplosionRadius = 2f;
    [Min(0)] public int ExplosionDamage = 25;
    [Min(0f)] public float TargetPrediction = 0f;
    [Min(0f)] public float MinAttackDistance = 0f;
    [Min(0f)] public float MaxAttackDistance = 30f;
    [Min(0.01f)] public float TargetSpreadRadius = 1.5f;
    [Header("Existing assets")]
    [SerializeField] private Animator animator;
    [SerializeField] private Transform leftMuzzle;
    [SerializeField] private Transform rightMuzzle;
    [SerializeField] private GameObject rocketPrefab;
    [SerializeField] private GameObject targetPrefab;
    [SerializeField] private ParticleSystem explosionPrefab;

    public AttackState State { get; private set; }
    public int PendingRocketCount => rocketRunner?.PendingCount ?? 0;
    private EnemyChaseMovement chase;
    private EnemyHealth health;
    public bool SecondPhase { get; private set; }
    private bool awaitingPhaseVolley;
    private const float RaiseWeaponsFraction = .75f;
    private const float PhaseTwoFraction = .5f;
    private bool raisingWeapons;
    private float raisedFor;

    internal void PlayDefeat()
    {
        if (explosionPrefab == null) return;
        var burst = Instantiate(explosionPrefab, transform.position, Quaternion.identity);
        burst.transform.localScale *= 1.65f;
        burst.Play();
        Destroy(burst.gameObject, 3f);
    }
    private PlayerHealth player;
    private Rigidbody2D playerBody;
    private CharacterMovement2D playerMovement;
    private float timer;
    private bool preparing;
    private bool attackTriggered;
    private int remainingShots;
    public bool IsBurstActive => State == AttackState.PreparingAttack ||
        State == AttackState.Firing || State == AttackState.BetweenShots;
    private Transform cachedTarget;
    private int handsLayer;
    private ParticleSystem[] muzzles;
    private RocketAttackRunner rocketRunner;

    private void Awake()
    {
        chase = GetComponent<EnemyChaseMovement>();
        health = GetComponent<EnemyHealth>();
        handsLayer = animator != null ? animator.GetLayerIndex("Hands1") : -1;
        var particles = new List<ParticleSystem>();
        if (leftMuzzle != null) particles.AddRange(leftMuzzle.GetComponentsInChildren<ParticleSystem>(true));
        if (rightMuzzle != null) particles.AddRange(rightMuzzle.GetComponentsInChildren<ParticleSystem>(true));
        muzzles = particles.ToArray();
        StopMuzzles();
        rocketRunner = new RocketAttackRunner(this, rocketPrefab, targetPrefab, explosionPrefab);
    }

    private void OnEnable()
    {
        SecondPhase = awaitingPhaseVolley = raisingWeapons = false;
        raisedFor = 0f;
        health.OnDied += OnBossDied;
        State = AttackState.Chasing;
        timer = AttackCooldown;
    }

    private bool CombatAllowed()
    {
        if (health == null || health.IsDead || player == null ||
            !player.isActiveAndEnabled || player.IsDead) return false;
        if (RunStateManager.Instance != null && RunStateManager.Instance.IsRunEnded) return false;
        var flow = RunFlowController.Instance;
        return flow == null || (flow.isActiveAndEnabled &&
            flow.Phase != RunPhase.Stopped && flow.Phase != RunPhase.Victory &&
            flow.Phase != RunPhase.FinalBossIntro);
    }

    private void Update()
    {
        if (chase.Target != cachedTarget)
        {
            cachedTarget = chase.Target;
            player = cachedTarget != null ? cachedTarget.GetComponent<PlayerHealth>() : null;
            playerBody = cachedTarget != null ? cachedTarget.GetComponent<Rigidbody2D>() : null;
            playerMovement = cachedTarget != null ? cachedTarget.GetComponent<CharacterMovement2D>() : null;
        }
        if (!CombatAllowed())
        {
            CancelAttack();
            return;
        }
        if (animator == null || !animator.isActiveAndEnabled || !chase.isActiveAndEnabled)
        {
            CancelAttack();
            return;
        }
        if (Time.timeScale == 0f || EnemyDebugAiFreeze.IsFrozen) return;
        if (!SecondPhase && RunFlowController.Instance?.FinalBoss == health)
        {
            if (health.CurrentHealth <= health.MaxHealth * PhaseTwoFraction)
                EnterSecondPhase();
            else if (State == AttackState.Chasing && health.CurrentHealth <= health.MaxHealth * RaiseWeaponsFraction)
                RaiseWeaponsOnApproach();
        }
        if (raisingWeapons) raisedFor += Time.deltaTime;

        if (IsBurstActive && !chase.IsAttackPaused) { CancelAttack(); return; }

        // Already-launched rockets advance independently of the animation/burst state.
        rocketRunner.Tick(Time.deltaTime, RocketSpawnHeight, ExplosionRadius, ExplosionDamage, CombatAllowed);
        if (!CombatAllowed()) { CancelAttack(); return; }
        timer -= Time.deltaTime;
        switch (State)
        {
            case AttackState.Chasing:
                float distance = Vector2.Distance(transform.position, player.transform.position);
                if ((timer <= 0f || awaitingPhaseVolley) && chase.enabled && distance >= MinAttackDistance && distance <= MaxAttackDistance)
                    BeginAttack();
                break;
            case AttackState.PreparingAttack:
                if (!preparing && timer <= 0f)
                {
                    preparing = true;
                    animator.SetTrigger("PAttack");
                    timer = Mathf.Max(0f, PreAttackDuration);
                }
                else if (preparing && !attackTriggered && timer <= 0f &&
                    animator.GetCurrentAnimatorStateInfo(handsLayer).IsName("animBossPrepareToShootIDle"))
                {
                    attackTriggered = true;
                    animator.SetTrigger("Attack");
                }
                break;
            case AttackState.Firing:
                // FireRocket consumes one event; wait for the authored nonlooping shot to exit.
                if (!animator.IsInTransition(handsLayer) &&
                    animator.GetCurrentAnimatorStateInfo(handsLayer).IsName("animHandsEmpty"))
                {
                    if (remainingShots > 0)
                    {
                        State = AttackState.BetweenShots;
                        timer = Mathf.Max(0f, DelayBetweenShots);
                        chase.PauseForAttack(timer + 2f);
                    }
                    else
                    {
                        RestoreMovement();
                        State = AttackState.Recovering;
                        timer = Mathf.Max(0f, RecoveryDuration);
                    }
                }
                break;
            case AttackState.BetweenShots:
                if (timer <= 0f) BeginShot(false);
                break;
            case AttackState.Recovering:
                if (timer <= 0f)
                {
                    RestoreMovement();
                    State = AttackState.Chasing;
                    timer = Mathf.Max(0.1f, AttackCooldown * (SecondPhase ? .78f : 1f));
                }
                break;
        }
    }

    // Only the hands anticipate the transition. Movement, range checks and the
    // normal attack cooldown are still owned by the chase state.
    private void RaiseWeaponsOnApproach()
    {
        if (raisingWeapons || handsLayer < 0 || timer <= 0f) return;
        float distance = Vector2.Distance(transform.position, player.transform.position);
        if (distance < MinAttackDistance || distance > MaxAttackDistance) return;
        raisingWeapons = true;
        raisedFor = 0f;
        animator.ResetTrigger("Attack");
        animator.SetTrigger("PAttack");
    }

    private void EnterSecondPhase()
    {
        SecondPhase = true;
        awaitingPhaseVolley = true;
        RunFlowController.Instance?.HandleBossSecondPhase(health);
    }

    private void BeginAttack()
    {
        if (animator == null || !animator.isActiveAndEnabled || handsLayer < 0 ||
            rocketPrefab == null || targetPrefab == null || explosionPrefab == null ||
            leftMuzzle == null || rightMuzzle == null) return;
        remainingShots = Mathf.Clamp(ShotsPerBurst, 1, 5);
        BeginShot(true);
    }

    private void BeginShot(bool first)
    {
        timer = first ? Mathf.Max(0f, StopDuration) : 0f;
        preparing = first && raisingWeapons;
        if (preparing)
        {
            // Credit only animation time already shown. Never skip the stop,
            // animation event, ground warning or rocket flight.
            timer += Mathf.Max(0f, PreAttackDuration - (SecondPhase ? raisedFor : 0f));
            raisingWeapons = false;
        }
        else animator.ResetTrigger("PAttack");
        chase.PauseForAttack(timer + (preparing ? 0f : Mathf.Max(0f, PreAttackDuration)) + 3f);
        animator.ResetTrigger("Attack");
        attackTriggered = false;
        State = AttackState.PreparingAttack;
    }

    // Called only by the authored Attack clip via BossRocketAnimationEvents.
    public void FireRocket()
    {
        if (!isActiveAndEnabled || State != AttackState.PreparingAttack ||
            !attackTriggered || !CombatAllowed() || animator == null || !animator.isActiveAndEnabled) return;
        if (!animator.GetCurrentAnimatorStateInfo(handsLayer).IsName("animBossShoot1") &&
            !(animator.IsInTransition(handsLayer) && animator.GetNextAnimatorStateInfo(handsLayer).IsName("animBossShoot1"))) return;
        State = AttackState.Firing; // Consume once, then launch BOTH hands.
        remainingShots--;
        awaitingPhaseVolley = false;
        chase.PauseForAttack(3f);
        Vector3 target = player.transform.position;
        if (playerBody != null) target += (Vector3)(playerBody.linearVelocity * Mathf.Max(0f, TargetPrediction));
        target.z = 0f;
        foreach (var muzzle in muzzles)
        {
            if (muzzle == null) continue;
            muzzle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            muzzle.Play(false);
        }
        // MovePosition clears linearVelocity after simulation. Sample the completed step,
        // including collisions, once for both hands. Other target types still use physics.
        Vector2 velocity = playerMovement != null ? playerMovement.MeasuredVelocity :
            playerBody != null ? playerBody.linearVelocity : Vector2.zero;
        Vector2 firstOffset = Vector2.zero;
        float spread = Mathf.Max(0.01f, TargetSpreadRadius);
        for (int i = 0; i < 2; i++)
        {
            Vector2 offset = Random.insideUnitCircle * spread;
            if (i == 0) firstOffset = offset;
            else if (Vector2.Distance(offset, firstOffset) < spread * .25f)
            {
                // Keep independently sampled targets visibly separated, even for near-identical samples.
                offset = firstOffset.sqrMagnitude > spread * spread * .01f
                    ? -firstOffset.normalized * spread : Vector2.right * spread;
            }
            // Keep the existing warning and fall time. Only the second impact leads the player.
            bool leadsPlayer = SecondPhase && i == 1 && velocity.sqrMagnitude > .25f;
            if (leadsPlayer)
                offset = velocity.normalized * (ExplosionRadius + .5f);
            Vector3 point = target + (Vector3)offset;
            Transform muzzle = i == 0 ? leftMuzzle : rightMuzzle;
            Vector3 origin = muzzle.position;
            float minDelay = Mathf.Max(.01f, Mathf.Min(RocketFallDelayMin, RocketFallDelayMax));
            float maxDelay = Mathf.Max(minDelay, Mathf.Max(RocketFallDelayMin, RocketFallDelayMax));
            rocketRunner.Launch(point, origin, Random.Range(minDelay, maxDelay),
                Mathf.Max(.05f, RocketFallDuration), ExplosionRadius, leadsPlayer);
        }
    }

    private void RestoreMovement()
    {
        if (chase != null) chase.ResumeAfterAttack();
    }

    private void StopMuzzles()
    {
        if (muzzles == null) return;
        foreach (var ps in muzzles)
            if (ps != null) ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    public void CancelAttack()
    {
        rocketRunner?.Cancel();
        if ((State != AttackState.Chasing || raisingWeapons) && animator != null)
        {
            animator.ResetTrigger("PAttack");
            animator.ResetTrigger("Attack");
            if (animator.isActiveAndEnabled && handsLayer >= 0)
                animator.Play("animHandsEmpty", handsLayer, 0f);
        }
        StopMuzzles();
        RestoreMovement();
        remainingShots = 0;
        raisingWeapons = awaitingPhaseVolley = false;
        raisedFor = 0f;
        State = AttackState.Chasing;
        timer = Mathf.Max(0.1f, AttackCooldown * (SecondPhase ? .78f : 1f));
    }

    private void OnDestroy() => rocketRunner?.Dispose();

    private void OnBossDied(EnemyHealth _) => CancelAttack();
    private void OnDisable()
    {
        if (health != null) health.OnDied -= OnBossDied;
        CancelAttack();
    }
}
