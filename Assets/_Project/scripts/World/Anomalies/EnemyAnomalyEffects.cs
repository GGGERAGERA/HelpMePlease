using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class EnemyAnomalyEffects : MonoBehaviour
{
    private struct ZoneEffect
    {
        public Object source;
        public float speedMultiplier;
        public Color tint;
        public uint order;
    }

    private readonly List<ZoneEffect> effects = new();
    private LocalAnomalyZone movementField;
    private bool tracksField;

    private EnemyMovement movement;
    private SpriteRenderer bodyRenderer;
    private Color baseColor = Color.white;
    private Color worldRuleTint = Color.white;
    private uint nextOrder;
    private bool hasBaseColor;

    public Color BaseColor => baseColor;

    public static EnemyAnomalyEffects GetOrCreate(EnemyHealth enemy)
    {
        if (enemy == null)
            return null;

        EnemyAnomalyEffects result =
            enemy.GetComponent<EnemyAnomalyEffects>();

        if (result == null)
            result = enemy.gameObject.AddComponent<EnemyAnomalyEffects>();

        result.ResolveReferences();
        return result;
    }

    private void Awake()
    {
        ResolveReferences();
    }

    public void EnterZone(
        Object source,
        float speedMultiplier,
        Color tint)
    {
        if (source == null)
            return;

        ResolveReferences();

        for (int i = 0; i < effects.Count; i++)
        {
            if (effects[i].source != source)
                continue;

            ZoneEffect updated = effects[i];
            updated.speedMultiplier = Mathf.Max(0.1f, speedMultiplier);
            updated.tint = tint;
            updated.order = ++nextOrder;
            effects[i] = updated;
            ApplyCombinedEffect();
            return;
        }

        effects.Add(new ZoneEffect
        {
            source = source,
            speedMultiplier = Mathf.Max(0.1f, speedMultiplier),
            tint = tint,
            order = ++nextOrder
        });
        ApplyCombinedEffect();
    }

    public void ExitZone(Object source)
    {
        if (ReferenceEquals(source, null))
            return;

        for (int i = effects.Count - 1; i >= 0; i--)
        {
            if (effects[i].source == source)
                effects.RemoveAt(i);
        }

        ApplyCombinedEffect();
    }

    public void SetBaseColor(Color color)
    {
        baseColor = color;
        hasBaseColor = true;
        ApplyTint();
    }

    // Presentation only: compose with the current base/territory tint without touching movement.
    public void SetWorldRuleTint(Color tint)
    {
        ResolveReferences();
        worldRuleTint = tint;
        ApplyTint();
    }

    private void LateUpdate()
    {
        if (tracksField && ResolveMovementField() != movementField) ApplyCombinedEffect();
        // Existing enemy clips also key SpriteRenderer.color. Compose Golden after
        // animation, through the same tint owner as territory and assignment FX.
        if (worldRuleTint != Color.white)
            ApplyTint();
    }

    private void ResolveReferences()
    {
        if (movement == null)
        {
            movement = GetComponent<EnemyMovement>();

            if (movement == null)
                movement = GetComponentInChildren<EnemyMovement>();

            if (movement == null)
                movement = GetComponentInParent<EnemyMovement>();
        }

        if (bodyRenderer == null)
        {
            EnemyWhiteFlash whiteFlash = GetComponent<EnemyWhiteFlash>();
            // Spawned can fire before EnemyWhiteFlash.Awake initializes its target.
            bodyRenderer = whiteFlash != null && whiteFlash.TargetRenderer != null
                ? whiteFlash.TargetRenderer
                : GetComponentInChildren<SpriteRenderer>();
        }

        if (!hasBaseColor && bodyRenderer != null)
        {
            baseColor = bodyRenderer.color;
            hasBaseColor = true;
        }
    }

    private LocalAnomalyZone ResolveMovementField()
    {
        var controller = LevelAnomalyController.Instance;
        return controller != null && controller.UsesSegmentedOrbitAnomalies
            ? controller.FindOrbitZone(transform.position, movementField) : null;
    }

    private bool InactiveField(Object source) => tracksField &&
        (source is StasisZone || source is BerserkZone) && source != movementField;

    private void ApplyCombinedEffect()
    {
        float combinedSpeed = 1f;
        // Physics can report both sides of a seam. Keep independent weapon slows.
        tracksField = LevelAnomalyController.Instance != null && LevelAnomalyController.Instance.UsesSegmentedOrbitAnomalies &&
            effects.Exists(effect => effect.source is StasisZone || effect.source is BerserkZone);
        movementField = tracksField ? ResolveMovementField() : null;

        for (int i = effects.Count - 1; i >= 0; i--)
        {
            if (effects[i].source == null)
            {
                effects.RemoveAt(i);
                continue;
            }

            if (!InactiveField(effects[i].source)) combinedSpeed *= effects[i].speedMultiplier;
        }

        if (movement != null)
            movement.SetAnomalySpeedMultiplier(combinedSpeed);

        ApplyTint();
    }

    private void ApplyTint()
    {
        if (bodyRenderer == null)
            return;

        int latestIndex = -1;
        uint latestOrder = 0;

        for (int i = 0; i < effects.Count; i++)
        {
            if (InactiveField(effects[i].source) || effects[i].order < latestOrder)
                continue;

            latestOrder = effects[i].order;
            latestIndex = i;
        }

        if (latestIndex < 0)
        {
            bodyRenderer.color = new Color(baseColor.r * worldRuleTint.r,
                baseColor.g * worldRuleTint.g, baseColor.b * worldRuleTint.b, baseColor.a);
            return;
        }

        Color tint = effects[latestIndex].tint;
        bodyRenderer.color = new Color(
            baseColor.r * tint.r * worldRuleTint.r,
            baseColor.g * tint.g * worldRuleTint.g,
            baseColor.b * tint.b * worldRuleTint.b,
            baseColor.a
        );
    }

    private void OnDisable()
    {
        worldRuleTint = Color.white;
        effects.Clear();
        movementField = null;
        tracksField = false;
        nextOrder = 0;

        if (movement != null)
            movement.SetAnomalySpeedMultiplier(1f);

        if (bodyRenderer != null && hasBaseColor)
            bodyRenderer.color = baseColor;
    }
}
