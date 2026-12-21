using System.Collections.Generic;
using UnityEngine;

public sealed class StasisZone : LocalAnomalyZone
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    , IAnomalyVisualTunable
#endif
{
    private static readonly int FadeId = Shader.PropertyToID("_Fade");
    private static readonly int EdgeWidthId =
        Shader.PropertyToID("_EdgeWidth");
    private static readonly int PulseSpeedId =
        Shader.PropertyToID("_PulseSpeed");
    private static readonly int RegionSizeId =
        Shader.PropertyToID("_RegionSize");
    private static readonly int VisualTimeId =
        Shader.PropertyToID("_VisualTime");
    private static readonly int InnerColorId =
        Shader.PropertyToID("_InnerColor");
    private static readonly int EdgeColorId =
        Shader.PropertyToID("_EdgeColor");

    [Header("Visual")]
    [SerializeField] private Material visualMaterial;
    [SerializeField] private Transform visualRoot;
    [SerializeField] private MeshRenderer visualRenderer;
    [Tooltip("Editor-only prefab preview. Runtime Initialize size still wins.")]
    [SerializeField] private Vector2 previewSize = new(4.5f, 3.2f);
    [SerializeField, Range(0.1f, 0.75f)] private float edgeWidth = 0.28f;
    [SerializeField, Min(0f)] private float pulseSpeed = 0.18f;
    [SerializeField, Range(0.6f, 1f)] private float fadeDuration = 0.8f;

    [Header("Optional Art Hooks")]
    [SerializeField] private AnomalyArtHookSet artHooks;

    [Header("Enemy Tint")]
    [SerializeField] private Color enemyTint =
        new(0.45f, 0.78f, 1f, 1f);

    private readonly Dictionary<EnemyHealth, int>
        enemyColliderCounts = new();
    private readonly Dictionary<Component, int>
        projectileColliderCounts = new();
    private readonly Dictionary<Component, int>
        pickupColliderCounts = new();

    private AnomalyArtHooks artHookRuntime;
    private MaterialPropertyBlock visualProperties;
    private CharacterMovement2D affectedMovement;
    private bool slowingPlayer;
    private float speedMultiplier = 0.65f;
    private float enemySpeedMultiplier = 0.65f;
    private float projectileSpeedMultiplier = 0.45f;
    internal float ProjectileScale => projectileSpeedMultiplier;
    private float pickupSpeedMultiplier = 0.5f;
    private float visualFade;
    private float targetVisualFade;
    private int playerColliderCount;
    private bool initialized;
    private bool effectCleared;
    private bool despawning;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private AnomalyVisualTuningValues originalVisualValues;
    private AnomalyVisualTuningValues debugVisualValues;
    private bool visualValuesCaptured;
#endif

    private void Awake()
    {
        ResolveVisual();
        artHookRuntime = AnomalyArtHooks.Create(
            transform, artHooks, "STASIS");
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying || visualRoot == null)
            return;

        previewSize = new Vector2(
            Mathf.Max(0.1f, previewSize.x),
            Mathf.Max(0.1f, previewSize.y));
        if (TryGetComponent(out BoxCollider2D previewCollider))
            previewCollider.size = previewSize;
        ConfigureVisual(previewSize);

        if (visualRenderer == null)
            visualRenderer = visualRoot.GetComponentInChildren<MeshRenderer>(true);

        if (visualRenderer == null)
            return;

        MaterialPropertyBlock previewProperties = new();
        visualRenderer.GetPropertyBlock(previewProperties);
        previewProperties.SetFloat(FadeId, 1f);
        previewProperties.SetFloat(EdgeWidthId, edgeWidth);
        previewProperties.SetFloat(PulseSpeedId, pulseSpeed);
        previewProperties.SetVector(RegionSizeId, previewSize);
        visualRenderer.SetPropertyBlock(previewProperties);
    }
#endif

    private void OnEnable()
    {
        EnemyHealth.Despawned += HandleEnemyDespawned;
        AnomalyProjectileLifecycle.Disabled += HandleProjectileDisabled;
        AnomalySpeedPickupLifecycle.Disabled += HandlePickupDisabled;
    }

    private void Update()
    {
        if (affectedMovement != null) RefreshPlayerSpeed();
        if (visualRenderer == null)
            return;

        visualFade = Mathf.MoveTowards(
            visualFade,
            targetVisualFade,
            Time.deltaTime / Mathf.Max(0.01f, fadeDuration)
        );
        ApplyVisualProperties();

        if (despawning && visualFade <= 0f)
            Destroy(gameObject);
    }

    protected override void InitializeFromData(
        LocalAnomalyData data,
        Vector2 areaSize)
    {
        float playerEffectMultiplier = RunStateManager.Instance != null
            ? RunStateManager.Instance.AnomalyModifiers.StasisPlayerEffectMultiplier
            : 1f;
        speedMultiplier = Mathf.Lerp(
            1f,
            data.PlayerSpeedMultiplier,
            playerEffectMultiplier);
        enemySpeedMultiplier = data.EnemySpeedMultiplier;
        projectileSpeedMultiplier = data.ProjectileSpeedMultiplier;
        pickupSpeedMultiplier = data.PickupSpeedMultiplier;
        ConfigureVisual(areaSize);
        artHookRuntime?.SetBoundarySize(areaSize);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        CaptureOriginalVisualValues();
#endif
        effectCleared = false;
        despawning = false;
        visualFade = 0f;
        targetVisualFade = 1f;
        ApplyVisualProperties();
        initialized = true;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!initialized || effectCleared)
            return;

        CharacterMovement2D movement =
            other.GetComponentInParent<CharacterMovement2D>();

        if (movement != null)
        {
            if (affectedMovement != null &&
                affectedMovement != movement)
            {
                return;
            }

            affectedMovement = movement;
            playerColliderCount++;

            if (playerColliderCount > 1)
                return;

            RefreshPlayerSpeed();
            Controller?.NotifyLocalZoneEntered(this, Data);
            return;
        }

        EnemyHealth enemy = other.GetComponentInParent<EnemyHealth>();

        if (enemy != null && !enemy.IsDead)
        {
            if (enemyColliderCounts.TryGetValue(enemy, out int enemyCount))
            {
                enemyColliderCounts[enemy] = enemyCount + 1;
                return;
            }

            enemyColliderCounts.Add(enemy, 1);
            EnemyAnomalyEffects.GetOrCreate(enemy)?.EnterZone(
                this,
                enemySpeedMultiplier,
                enemyTint
            );
            return;
        }

        IAnomalySpeedPickup pickup = FindPickup(other);

        if (pickup != null && pickup.PickupComponent != null)
        {
            Component pickupComponent = pickup.PickupComponent;

            if (pickupColliderCounts.TryGetValue(
                    pickupComponent,
                    out int pickupCount))
            {
                pickupColliderCounts[pickupComponent] = pickupCount + 1;
                return;
            }

            pickupColliderCounts.Add(pickupComponent, 1);
            pickup.SetAnomalySpeedMultiplier(
                this,
                pickupSpeedMultiplier
            );
            return;
        }

        IAnomalySpeedProjectile projectile = FindProjectile(other);

        // EnemyProjectile integrates the portion of its sweep inside the field itself.
        if (projectile is EnemyProjectile && Controller != null && Controller.UsesSegmentedOrbitAnomalies) return;
        if (projectile == null || projectile.ProjectileComponent == null)
            return;

        Component projectileComponent = projectile.ProjectileComponent;

        if (projectileColliderCounts.TryGetValue(
                projectileComponent,
                out int projectileCount))
        {
            projectileColliderCounts[projectileComponent] =
                projectileCount + 1;
            return;
        }

        projectileColliderCounts.Add(projectileComponent, 1);
        projectile.SetAnomalySpeedMultiplier(
            this,
            projectileSpeedMultiplier
        );
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        CharacterMovement2D movement =
            other.GetComponentInParent<CharacterMovement2D>();

        if (movement != null)
        {
            if (movement != affectedMovement)
                return;

            playerColliderCount = Mathf.Max(
                0,
                playerColliderCount - 1
            );

            if (playerColliderCount > 0)
                return;

            RemoveEffect(movement);
            affectedMovement = null;
            Controller?.NotifyLocalZoneExited(this);
            return;
        }

        EnemyHealth enemy = other.GetComponentInParent<EnemyHealth>();

        if (enemy != null &&
            enemyColliderCounts.TryGetValue(enemy, out int enemyCount))
        {
            enemyCount--;

            if (enemyCount > 0)
            {
                enemyColliderCounts[enemy] = enemyCount;
                return;
            }

            enemyColliderCounts.Remove(enemy);
            enemy.GetComponent<EnemyAnomalyEffects>()?.ExitZone(this);
            return;
        }

        IAnomalySpeedPickup pickup = FindPickup(other);
        Component pickupComponent = pickup?.PickupComponent;

        if (pickupComponent != null &&
            pickupColliderCounts.TryGetValue(
                pickupComponent,
                out int pickupCount))
        {
            pickupCount--;

            if (pickupCount > 0)
            {
                pickupColliderCounts[pickupComponent] = pickupCount;
                return;
            }

            pickupColliderCounts.Remove(pickupComponent);
            pickup.RemoveAnomalySpeedMultiplier(this);
            return;
        }

        IAnomalySpeedProjectile projectile = FindProjectile(other);
        Component projectileComponent = projectile?.ProjectileComponent;

        if (projectileComponent == null ||
            !projectileColliderCounts.TryGetValue(
                projectileComponent,
                out int projectileCount))
        {
            return;
        }

        projectileCount--;

        if (projectileCount > 0)
        {
            projectileColliderCounts[projectileComponent] = projectileCount;
            return;
        }

        projectileColliderCounts.Remove(projectileComponent);
        projectile.RemoveAnomalySpeedMultiplier(this);
    }

    private void RefreshPlayerSpeed()
    {
        bool inside = Controller == null || !Controller.UsesSegmentedOrbitAnomalies || Controller.PlayerZone == this;
        if (slowingPlayer == inside) return;
        slowingPlayer = inside;
        if (inside) affectedMovement.SetAnomalySpeedMultiplier(this, speedMultiplier);
        else affectedMovement.RemoveAnomalySpeedMultiplier(this);
    }

    private void RemoveEffect(CharacterMovement2D movement)
    {
        slowingPlayer = false;
        if (ReferenceEquals(movement, null))
            return;

        if (movement != null)
            movement.RemoveAnomalySpeedMultiplier(this);
    }

    public void ClearEffect()
    {
        if (effectCleared)
            return;

        effectCleared = true;

        if (!ReferenceEquals(affectedMovement, null) &&
            playerColliderCount > 0)
        {
            RemoveEffect(affectedMovement);
        }

        if (playerColliderCount > 0)
            Controller?.NotifyLocalZoneExited(this);

        affectedMovement = null;
        playerColliderCount = 0;

        foreach (EnemyHealth enemy in enemyColliderCounts.Keys)
        {
            if (enemy != null)
                enemy.GetComponent<EnemyAnomalyEffects>()?.ExitZone(this);
        }

        enemyColliderCounts.Clear();

        foreach (Component component in projectileColliderCounts.Keys)
        {
            if (component is IAnomalySpeedProjectile projectile)
                projectile.RemoveAnomalySpeedMultiplier(this);
        }

        projectileColliderCounts.Clear();

        foreach (Component component in pickupColliderCounts.Keys)
        {
            if (component is IAnomalySpeedPickup pickup)
                pickup.RemoveAnomalySpeedMultiplier(this);
        }

        pickupColliderCounts.Clear();

        if (AreaCollider != null)
            AreaCollider.enabled = false;
    }

    public override void Despawn()
    {
        if (despawning)
            return;

        ClearEffect();
        despawning = true;
        targetVisualFade = 0f;

        if (visualRenderer == null)
            Destroy(gameObject);
    }

    private void ResolveVisual()
    {
        if (visualRoot == null)
        {
            Debug.LogWarning(
                "[StasisZone] Serialized VisualRoot is missing.",
                this);
            return;
        }

        if (visualRenderer == null)
        {
            visualRenderer = visualRoot.GetComponentInChildren<MeshRenderer>(true);
        }

        if (visualRenderer == null)
        {
            Debug.LogWarning(
                "[StasisZone] Serialized VisualRoot has no MeshRenderer.",
                this);
            return;
        }

        visualProperties = new MaterialPropertyBlock();
        ApplyVisualProperties();
    }

    private void ConfigureVisual(Vector2 areaSize)
    {
        if (visualRoot == null)
            return;

        visualRoot.localScale =
            new Vector3(areaSize.x, areaSize.y, 1f);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public string VisualTypeName => "STASIS";

    public AnomalyVisualTuningCapabilities VisualCapabilities =>
        AnomalyVisualTuningCapabilities.PrimaryColor |
        AnomalyVisualTuningCapabilities.FillColor |
        AnomalyVisualTuningCapabilities.FillAlpha |
        AnomalyVisualTuningCapabilities.BoundaryWidth |
        AnomalyVisualTuningCapabilities.BoundaryAlpha |
        AnomalyVisualTuningCapabilities.VisualScale |
        AnomalyVisualTuningCapabilities.PulseSpeed;

    public AnomalyVisualTuningValues VisualValues => debugVisualValues;

    public void ApplyVisualValues(AnomalyVisualTuningValues values)
    {
        debugVisualValues = values;
        debugVisualValues.PrimaryColor = ClampColor(values.PrimaryColor);
        debugVisualValues.FillColor = ClampColor(values.FillColor);
        debugVisualValues.FillAlpha = Mathf.Clamp01(values.FillAlpha);
        debugVisualValues.FillColor.a = debugVisualValues.FillAlpha;
        debugVisualValues.BoundaryWidth = Mathf.Clamp(
            values.BoundaryWidth, 0.01f, 3f);
        debugVisualValues.BoundaryAlpha = Mathf.Clamp01(
            values.BoundaryAlpha);
        debugVisualValues.VisualScale = Mathf.Clamp(
            values.VisualScale, 0.25f, 3f);
        debugVisualValues.PulseSpeed = Mathf.Clamp(
            values.PulseSpeed, 0f, 10f);
        edgeWidth = debugVisualValues.BoundaryWidth;
        pulseSpeed = debugVisualValues.PulseSpeed;
        ConfigureVisual(AreaSize * debugVisualValues.VisualScale);
        ApplyVisualProperties();
    }

    public void ResetVisualValues()
    {
        if (visualValuesCaptured)
            ApplyVisualValues(originalVisualValues);
    }

    private void CaptureOriginalVisualValues()
    {
        if (visualValuesCaptured)
            return;

        Material sourceMaterial = visualRenderer != null
            ? visualRenderer.sharedMaterial
            : visualMaterial;
        Color inner = sourceMaterial != null &&
            sourceMaterial.HasProperty(InnerColorId)
                ? sourceMaterial.GetColor(InnerColorId)
                : Color.clear;
        Color edge = sourceMaterial != null &&
            sourceMaterial.HasProperty(EdgeColorId)
                ? sourceMaterial.GetColor(EdgeColorId)
                : Color.white;
        debugVisualValues = new AnomalyVisualTuningValues
        {
            PrimaryColor = edge,
            FillColor = inner,
            FillAlpha = inner.a,
            BoundaryWidth = edgeWidth,
            BoundaryAlpha = 1f,
            VisualScale = 1f,
            PulseSpeed = pulseSpeed
        };
        originalVisualValues = debugVisualValues;
        visualValuesCaptured = true;
    }

    private static Color ClampColor(Color value)
    {
        return new Color(
            Mathf.Clamp01(value.r),
            Mathf.Clamp01(value.g),
            Mathf.Clamp01(value.b),
            Mathf.Clamp01(value.a)
        );
    }
#endif

    private void ApplyVisualProperties()
    {
        if (visualRenderer == null || visualProperties == null)
            return;

        visualProperties.SetFloat(FadeId, visualFade);
        visualProperties.SetFloat(EdgeWidthId, edgeWidth);
        visualProperties.SetFloat(PulseSpeedId, pulseSpeed);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (visualValuesCaptured)
        {
            Color fill = debugVisualValues.FillColor;
            fill.a = debugVisualValues.FillAlpha;
            Color edge = debugVisualValues.PrimaryColor;
            edge.a *= debugVisualValues.BoundaryAlpha;
            visualProperties.SetColor(InnerColorId, fill);
            visualProperties.SetColor(EdgeColorId, edge);
            visualProperties.SetVector(
                RegionSizeId,
                AreaSize * debugVisualValues.VisualScale
            );
        }
        else
#endif
            visualProperties.SetVector(RegionSizeId, AreaSize);
        visualProperties.SetFloat(VisualTimeId, Time.time);
        visualRenderer.SetPropertyBlock(visualProperties);
    }

    private void OnDisable()
    {
        EnemyHealth.Despawned -= HandleEnemyDespawned;
        AnomalyProjectileLifecycle.Disabled -= HandleProjectileDisabled;
        AnomalySpeedPickupLifecycle.Disabled -= HandlePickupDisabled;
        ClearEffect();
    }

    private void HandleEnemyDespawned(EnemyHealth enemy)
    {
        if (enemy == null || !enemyColliderCounts.Remove(enemy))
            return;

        enemy.GetComponent<EnemyAnomalyEffects>()?.ExitZone(this);
    }

    private void HandleProjectileDisabled(Component projectile)
    {
        if (ReferenceEquals(projectile, null))
            return;

        projectileColliderCounts.Remove(projectile);
    }

    private void HandlePickupDisabled(Component pickup)
    {
        if (ReferenceEquals(pickup, null))
            return;

        pickupColliderCounts.Remove(pickup);
    }

    private static IAnomalySpeedPickup FindPickup(Collider2D other)
    {
        ExperiencePickup experience =
            other.GetComponentInParent<ExperiencePickup>();

        if (experience != null)
            return experience;

        return other.GetComponentInParent<GoldenCoinPickup>();
    }

    private static IAnomalySpeedProjectile FindProjectile(Collider2D other)
    {
        Bullet bullet = other.GetComponentInParent<Bullet>();

        if (bullet != null)
            return bullet;

        ExplosiveProjectile explosive =
            other.GetComponentInParent<ExplosiveProjectile>();

        if (explosive != null)
            return explosive;

        return other.GetComponentInParent<EnemyProjectile>();
    }
}
