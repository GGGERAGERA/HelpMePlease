using UnityEngine;

// Sample/reroute input after ORBITAL interaction (-200), before station combat (0).
[DefaultExecutionOrder(-100)]
public class CharacterMovement2D : MonoBehaviour, IAnomalyExternalVelocity
{
    public event System.Action<float> Travelled;
    public event System.Action MovementInputUsed;
    public event System.Action DashStarted;
    // One directional consumer (e.g. ORBITAL steering), applied after the existing input source.
    public System.Func<Vector2, Vector2> DirectionalInputFilter { get; set; }
    private Vector2 previousPhysicsPosition;
    private float measuredMovementSpeed;
    private bool hadMovementIntent;
    [Header("Движение")]
    [UnityEngine.Serialization.FormerlySerializedAs("speed")]
    [SerializeField] private float baseMoveSpeed = 5f;
    private float? calculatedMoveSpeed;
    public float speed => (calculatedMoveSpeed ?? baseMoveSpeed) * runUpgradeSpeedMultiplier;
    internal float AuthoredMoveSpeed => baseMoveSpeed;

    // Only PlayerLoadoutFactory supplies the calculated character/meta value.
    internal void ApplyCalculatedMoveSpeed(float value)
    {
        calculatedMoveSpeed = Mathf.Max(0f, value);
    }

    private Rigidbody2D rb;
    private Animator animator;

    [Header("Movement Feel")]
    [SerializeField] private float acceleration = 18f;
    [SerializeField] private float deceleration = 22f;

    [Header("Hit Knockback")]
    [SerializeField, Min(0f)] private float hitKnockbackSpeed = 4f;
    [SerializeField, Min(0.01f)] private float hitKnockbackDuration = 0.12f;

    [Header("Dash")]
    [SerializeField, Min(0.01f)] private float dashDistance = 3f;
    [SerializeField, Min(0.01f)] private float dashDuration = 0.15f;
    [SerializeField, Min(0f)] private float dashCooldown = 3f;
    [SerializeField] private KeyCode dashKey = KeyCode.Space;

    private Vector2 moveInput;
    private Vector2 currentVelocity;
    private Vector2 lastMoveDirection = Vector2.right;
    private Vector2 dashDirection;
    private float dashTimeRemaining;
    private float dashCooldownRemaining;
    private bool isDashing;
    private Vector2 hitKnockbackVelocity;
    private float hitKnockbackTimeRemaining;
    private float anomalySpeedMultiplier = 1f;
    private float legacyAnomalySpeedMultiplier = 1f;
    private readonly AnomalySpeedMultiplierStack anomalySpeedSources = new();
    private float worldRuleSpeedMultiplier = 1f;
    private float runUpgradeSpeedMultiplier = 1f;
    private Vector2 worldRuleExternalVelocity;
    private readonly AnomalyExternalVelocityStack
        anomalyExternalVelocity = new();

    private const float DashCollisionSkin = 0.02f;
    private readonly System.Collections.Generic.List<RaycastHit2D> dashHits = new(8);
    private readonly System.Collections.Generic.List<Collider2D> dashColliders = new(2);
    private ContactFilter2D dashContactFilter = new() { useTriggers = false };

    [SerializeField] private Transform visualRoot;
    private float visualRootScaleMagnitudeX = 1f;
    private Quaternion restRotation;
    private float restHeight;
    private bool posing;
    private float facingScaleSign = 1f;
    private bool hasFacingDirection;

    public Transform VisualRoot => visualRoot;
    public Vector2 LastMoveDirection => lastMoveDirection;
    public bool HasMovementInput => moveInput.sqrMagnitude > .01f;
    public float MeasuredMovementSpeed => measuredMovementSpeed;
    public Vector2 MeasuredVelocity { get; private set; }

    // Optional input ownership; physics, animation and status effects remain here.
    public System.Func<Vector2> MovementIntent { get; set; }
    private float bulletTimeControlMultiplier = 1f;
    // The station's time owner supplies one modifier for locomotion, dash and its animation.
    public float BulletTimeControlMultiplier
    {
        get => bulletTimeControlMultiplier;
        internal set
        {
            if (animator != null) animator.speed *= value / bulletTimeControlMultiplier;
            bulletTimeControlMultiplier = value;
        }
    }

    public void SetVisualRoot(Transform value)
    {
        RestorePose();
        visualRoot = value;
        animator = visualRoot != null
            ? visualRoot.GetComponentInParent<Animator>()
            : GetComponentInChildren<Animator>();
        CacheVisualPose();
        ApplyFacing();
    }

    public float DashCooldown => Mathf.Max(0f, dashCooldown);
    public float DashCooldownRemaining =>
        Mathf.Max(0f, dashCooldownRemaining);
    public float DashCooldownProgress => dashCooldown <= 0f
        ? 1f
        : 1f - Mathf.Clamp01(dashCooldownRemaining / dashCooldown);
    public bool IsDashReady => !isDashing && dashCooldownRemaining <= 0f;
    public KeyCode DashKey => dashKey;

    private float FieldSpeed => anomalySpeedMultiplier * AnomalyCarrier.PlayerSpeed(transform.position);
    public float WalkingSpeed => speed * FieldSpeed * worldRuleSpeedMultiplier * BulletTimeControlMultiplier;
    public float WalkingAcceleration => acceleration * BulletTimeControlMultiplier * BulletTimeControlMultiplier;

    public Vector2 ForecastWalkingDisplacement(Vector2 intent, float seconds)
    {
        Vector2 velocity = currentVelocity;
        Vector2 displacement = Vector2.zero;
        Vector2 target = Vector2.ClampMagnitude(intent, 1f) * speed * FieldSpeed * worldRuleSpeedMultiplier;
        int steps = Mathf.Max(1, Mathf.CeilToInt(seconds / Time.fixedDeltaTime));
        float step = seconds / steps;
        float rate = intent.sqrMagnitude > .01f ? acceleration : deceleration;
        for (int i = 0; i < steps; i++)
        {
            velocity = Vector2.MoveTowards(velocity, target, rate * step * BulletTimeControlMultiplier);
            displacement += (velocity * BulletTimeControlMultiplier + worldRuleExternalVelocity + anomalyExternalVelocity.Value) * step;
        }
        return displacement;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public float DebugAcceleration => acceleration;
    public float DebugDeceleration => deceleration;

    public void SetDebugAcceleration(float value) =>
        acceleration = Mathf.Max(0f, value);
    public void SetDebugDeceleration(float value) =>
        deceleration = Mathf.Max(0f, value);
#endif

    void Start()
    {
        rb = GetComponent<Rigidbody2D>();
        animator = GetComponentInChildren<Animator>();
        CacheVisualPose();

        if (rb != null)
        {
            previousPhysicsPosition = rb.position;
            rb.gravityScale = 0f;
            rb.freezeRotation = true;
        }

    }

    void Update()
    {
        if (SceneTransitionOverlay.IsTransitioning) { moveInput = Vector2.zero; return; }
        moveInput = MovementIntent != null ? Vector2.ClampMagnitude(MovementIntent(), 1f) : new Vector2(
            Input.GetAxisRaw("Horizontal"),
            Input.GetAxisRaw("Vertical")
        ).normalized;

        if (DirectionalInputFilter != null) moveInput = DirectionalInputFilter(moveInput);
        if (MovementIntent == null && Time.timeScale > 0f && moveInput.sqrMagnitude > .01f)
            MovementInputUsed?.Invoke();

        if (moveInput.sqrMagnitude > 0.01f)
            lastMoveDirection = moveInput;

        if (Time.timeScale > 0f)
        {
            dashCooldownRemaining = Mathf.Max(
                0f,
                dashCooldownRemaining - Time.deltaTime
            );

            if (MovementIntent == null && Input.GetKeyDown(dashKey))
                TryStartDash();
        }

        UpdateFacing(moveInput.x);
        UpdateActionPose();

        if (animator != null)
            animator.SetFloat("Speed", rb != null
                ? Mathf.Clamp01(measuredMovementSpeed / Mathf.Max(.01f,
                    speed * FieldSpeed * worldRuleSpeedMultiplier * BulletTimeControlMultiplier))
                : moveInput.magnitude);
    }

    private void CacheVisualPose()
    {
        if (visualRoot == null)
            return;

        float scaleX = visualRoot.localScale.x;
        restRotation = visualRoot.localRotation;
        restHeight = visualRoot.localScale.y;
        visualRootScaleMagnitudeX = Mathf.Max(0.0001f, Mathf.Abs(scaleX));
        if (!hasFacingDirection && !Mathf.Approximately(scaleX, 0f))
            facingScaleSign = Mathf.Sign(scaleX);
    }

    // The feet stay planted. Only the sprite follows the accepted dash or hit,
    // using the same clock as its displacement (including interruptions).
    private void UpdateActionPose()
    {
        if (visualRoot == null) return;
        if (isDashing)
        {
            float weight = Mathf.SmoothStep(0f, 1f, dashTimeRemaining / (dashDuration * .6f));
            ApplyPose(-16f * dashDirection.x * weight, 1f - .14f * weight);
        }
        else if (hitKnockbackTimeRemaining > 0f)
        {
            float weight = hitKnockbackTimeRemaining / hitKnockbackDuration;
            ApplyPose(-11f * hitKnockbackVelocity.normalized.x * weight, 1f - .18f * weight);
        }
        else RestorePose();
    }

    private void ApplyPose(float angle, float height)
    {
        visualRoot.localRotation = restRotation * Quaternion.Euler(0f, 0f, angle);
        var scale = visualRoot.localScale;
        scale.y = restHeight * height;
        visualRoot.localScale = scale;
        posing = true;
    }

    private void RestorePose()
    {
        if (posing && visualRoot != null) ApplyPose(0f, 1f);
        posing = false;
    }

    private void UpdateFacing(float horizontalInput)
    {
        if (horizontalInput == 0f || visualRoot == null)
            return;

        facingScaleSign = -Mathf.Sign(horizontalInput);
        hasFacingDirection = true;
        ApplyFacing();
    }

    private void ApplyFacing()
    {
        if (visualRoot == null)
            return;

        Vector3 scale = visualRoot.localScale;
        scale.x = visualRootScaleMagnitudeX * facingScaleSign;
        visualRoot.localScale = scale;
    }
    public void SetAnomalySpeedMultiplier(float multiplier)
    {
        legacyAnomalySpeedMultiplier = Mathf.Max(0.1f, multiplier);
        RefreshAnomalySpeedMultiplier();
    }
    public void SetAnomalySpeedMultiplier(
        Object source,
        float multiplier)
    {
        anomalySpeedSources.Set(source, multiplier);
        RefreshAnomalySpeedMultiplier();
    }
    public void RemoveAnomalySpeedMultiplier(Object source)
    {
        anomalySpeedSources.Remove(source);
        RefreshAnomalySpeedMultiplier();
    }
    private void RefreshAnomalySpeedMultiplier()
    {
        anomalySpeedMultiplier = legacyAnomalySpeedMultiplier *
            anomalySpeedSources.Value;
    }
    public void SetWorldRuleSpeedMultiplier(float multiplier)
    {
        worldRuleSpeedMultiplier = Mathf.Max(0.1f, multiplier);
    }
    public void SetWorldRuleExternalVelocity(Vector2 velocity)
    {
        worldRuleExternalVelocity = velocity;
    }
    public void SetRunUpgradeMoveSpeedMultiplier(float multiplier)
    {
        multiplier = Mathf.Max(0.1f, multiplier);
        runUpgradeSpeedMultiplier = multiplier;
    }
    public float RunUpgradeMoveSpeedMultiplier => runUpgradeSpeedMultiplier;
    public Component ExternalVelocityComponent => this;
    public void SetAnomalyExternalVelocity(
        Object source,
        Vector2 velocity)
    {
        anomalyExternalVelocity.Set(source, velocity);
    }
    public void RemoveAnomalyExternalVelocity(Object source)
    {
        anomalyExternalVelocity.Remove(source);
    }

    private void FixedUpdate()
    {
        if (SceneTransitionOverlay.IsTransitioning)
        {
            if (rb != null) rb.linearVelocity = Vector2.zero;
            MeasuredVelocity = Vector2.zero;
            return;
        }
        if (rb == null)
            return;

        // Accelerated simulations can run several physics steps per rendered frame.
        Vector2 displacement = rb.position - previousPhysicsPosition;
        float travelled = displacement.magnitude;
        previousPhysicsPosition = rb.position;
        // MovePosition clears its temporary velocity after simulation. Animate the
        // completed displacement instead, including collision response, not input intent.
        MeasuredVelocity = travelled < 2f ? displacement / Time.fixedDeltaTime : Vector2.zero;
        measuredMovementSpeed = travelled < 2f ? travelled / Time.fixedDeltaTime : 0f;
        // Measure completed physics movement; holding a wall or teleporting is not walking.
        if (hadMovementIntent && travelled > 0f && travelled < 2f) Travelled?.Invoke(travelled);
        hadMovementIntent = HasMovementInput;
        if (MovementIntent != null) moveInput = Vector2.ClampMagnitude(MovementIntent(), 1f);

        if (isDashing)
        {
            UpdateDash();
            return;
        }

        Vector2 targetVelocity =
            moveInput *
            speed *
            FieldSpeed *
            worldRuleSpeedMultiplier;

        float rate = moveInput.sqrMagnitude > 0.01f
            ? acceleration
            : deceleration;

        currentVelocity = Vector2.MoveTowards(
            currentVelocity,
            targetVelocity,
            rate * Time.fixedDeltaTime * BulletTimeControlMultiplier
        );


        UpdateHitKnockback();

        rb.MovePosition(
            rb.position +
            (currentVelocity * BulletTimeControlMultiplier +
             hitKnockbackVelocity +
             worldRuleExternalVelocity +
             anomalyExternalVelocity.Value) * Time.fixedDeltaTime
        );

    }

    public void ApplyKnockback(Vector2 direction)
    {
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        if (isDashing)
            EndDash();

        hitKnockbackVelocity = direction.normalized * hitKnockbackSpeed;
        hitKnockbackTimeRemaining = hitKnockbackDuration;
    }

    private void UpdateHitKnockback()
    {
        if (hitKnockbackTimeRemaining <= 0f)
        {
            hitKnockbackVelocity = Vector2.zero;
            return;
        }

        hitKnockbackTimeRemaining = Mathf.Max(
            0f,
            hitKnockbackTimeRemaining - Time.fixedDeltaTime
        );

        float remainingRatio = hitKnockbackTimeRemaining /
            Mathf.Max(0.01f, hitKnockbackDuration);
        hitKnockbackVelocity = hitKnockbackVelocity.normalized *
            hitKnockbackSpeed * remainingRatio;
    }

    private void TryStartDash()
    {
        if (isDashing || dashCooldownRemaining > 0f || rb == null)
            return;

        Vector2 direction = moveInput.sqrMagnitude > 0.01f
            ? moveInput
            : lastMoveDirection;

        if (direction.sqrMagnitude <= 0.01f)
            return;

        dashDirection = direction.normalized;
        dashTimeRemaining = Mathf.Max(0.01f, dashDuration);
        dashCooldownRemaining = Mathf.Max(0f, dashCooldown);
        currentVelocity = Vector2.zero;
        isDashing = true;
        DashStarted?.Invoke();
    }

    private void UpdateDash()
    {
        float stepTime = Mathf.Min(Time.fixedDeltaTime * BulletTimeControlMultiplier, dashTimeRemaining);
        float dashSpeed = Mathf.Max(0.01f, dashDistance) /
            Mathf.Max(0.01f, dashDuration);
        float desiredDistance = dashSpeed * stepTime;
        float allowedDistance = GetAllowedDashDistance(desiredDistance);

        if (allowedDistance > 0f)
        {
            rb.MovePosition(
                rb.position +
                dashDirection * allowedDistance +
                (worldRuleExternalVelocity +
                 anomalyExternalVelocity.Value) * (stepTime / BulletTimeControlMultiplier)
            );
        }

        dashTimeRemaining -= stepTime;

        bool hitObstacle = allowedDistance + DashCollisionSkin < desiredDistance;

        if (dashTimeRemaining <= 0f || hitObstacle)
            EndDash();
    }

    private float GetAllowedDashDistance(float desiredDistance)
    {
        float allowedDistance = desiredDistance;
        rb.GetAttachedColliders(dashColliders);
        foreach (var source in dashColliders)
        {
            if (!source.enabled || source.isTrigger) continue;
            // Queries do not resolve the target's collision overrides. Cast only
            // physical shapes, then apply the same pair rules as normal movement.
            int hitCount = source.Cast(dashDirection, dashContactFilter,
                dashHits, desiredDistance + DashCollisionSkin);
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit2D hit = dashHits[i];
                if (hit.collider == null || !source.CanContact(hit.collider)) continue;
                allowedDistance = Mathf.Min(allowedDistance,
                    Mathf.Max(0f, hit.distance - DashCollisionSkin));
            }
        }
        return allowedDistance;
    }

    private void EndDash()
    {
        isDashing = false;
        dashTimeRemaining = 0f;
        currentVelocity = Vector2.zero;
    }

    private void OnDisable()
    {
        RestorePose();
        BulletTimeControlMultiplier = 1f;
        MovementIntent = null;
        moveInput = Vector2.zero;
        currentVelocity = Vector2.zero;
        measuredMovementSpeed = 0f;
        MeasuredVelocity = Vector2.zero;
        if (animator != null) animator.SetFloat("Speed", 0f);
        dashDirection = Vector2.zero;
        dashTimeRemaining = 0f;
        dashCooldownRemaining = 0f;
        isDashing = false;
        hitKnockbackVelocity = Vector2.zero;
        hitKnockbackTimeRemaining = 0f;
        worldRuleExternalVelocity = Vector2.zero;
        anomalyExternalVelocity.Clear();
        anomalySpeedSources.Clear();
        legacyAnomalySpeedMultiplier = 1f;
        anomalySpeedMultiplier = 1f;
    }
}
