using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Subject42.Combat.OrbitalStation
{
    [DisallowMultipleComponent]
    public sealed partial class OrbitalStationRuntime : MonoBehaviour
    {
        private enum PlacementStep { None, Ring, Mount }

        public enum RmbMode { BulletTime, Repulse, ReverseRotation }
        public RmbMode RightMouseMode { get; set; } = RmbMode.BulletTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool DebugBulletTimeHeld { get; set; }
#if UNITY_EDITOR
        public int? TestRigTurn { get; set; }
        public Vector2? TestRigAimWorld { get; set; }
#endif
        public bool LabShiftBulletTime { get; set; }
        public System.Func<float, bool, bool, bool> LabShiftInput { get; set; }
        public System.Action LabInputSuspended { get; set; }
        public bool DebugRotationPaused { get; set; }
        public void DebugReverseRotation()
        {
            rotationSign *= -1;
            foreach (var ring in rings) ring.PulseVisual();
        }
#endif
        [Header("Bullet Time")]
        [SerializeField] private BulletTimeAbility bulletTime = new();
        public BulletTimeAbility BulletTime => bulletTime;
        // Existing onboarding/HUD binding; both read this same ability state.
        public BulletTimeAbility SlowField => bulletTime;
        public float SlowFieldRadius
        {
            get
            {
                if (Rig!=null) return Rig.PresentationRadius;
                float radius = 0f;
                foreach (var ring in rings)
                    if (ring.IsActive) radius = Mathf.Max(radius, ring.Geometry.MaximumRadius(ring.Radius));
                return radius;
            }
        }
        public const float RepulseRadius = 3f;
        public const float RepulseCooldown = 2.5f;
        public const float RepulseForce = 8f;
        private int rotationSign = 1;
        private float repulseCooldown;
        private LineRenderer repulseRing;
        private float repulseAge = 1f;
        private readonly List<(EnemyMovement movement, Vector2 velocity)> repulsedEnemies = new();

        private readonly List<OrbitalRingRuntime> rings = new();
        private readonly List<OrbitalModuleRuntime> modules = new();
        private readonly List<(LineRenderer line, Color color, float startedAt, float expiresAt,
            OrbitalFlashFamily family, float width)> flashes = new(128);
        private readonly Stack<LineRenderer> idleFlashes = new(128);
        private readonly Dictionary<(int First, int Second), LineRenderer> linkLines = new();
        private readonly HashSet<(int First, int Second)> activeLinkPairs = new();
        private readonly List<(int First, int Second)> resolvedLinkPairs = new();
        private int resolvedLinkRevision = -1;
        private readonly List<(int First, int Second)> staleLinkPairs = new();
        private Transform runtimeRoot;
        private OrbitalStationView authoredView;
        private GameObject boundPlayer;
        private Material lineMaterial;
        private Sprite sharedSprite;
        private Sprite sharedCircleSprite;
        private RunStateManager runStateManager;
        private PlacementStep placementStep;
        private OrbitalModuleKind pendingKind;
        private OrbitalRingRuntime placementRing;
        private OrbitalRingRuntime selectedRing;
        private bool initialized;
        private bool segmentedOrbit, telekineticRig;
        public Subject42.Combat.Telekinetic.TelekineticRig Rig { get; private set; }
        // World events sample the very same world point as directed fire.
        // Never reuse a previous aim when the pointer leaves gameplay or the rig stops.
        private Vector2? directedPointer;
        private int directedPointerFrame = -1;
        internal Vector2? DirectedPointer => directedPointerFrame == Time.frameCount && isActiveAndEnabled && initialized
            ? directedPointer : null;

        public bool UsesTelekineticRig => State?.UsesTelekineticRig==true;
        public bool UsesSegmentedOrbit => State != null && State.UsesSegmentedOrbit;
        public float RotationEnergy => State.RotationEnergy;
        private bool tearingDown;
        private bool restoreFailed;
        private OrbitalRelocationController relocation;
        private CustomOrbitDrawing customDrawing;
        private CameraFollow drawCameraRig;
        private int drawingRingId, drawnInBatch;
        public bool HasPendingCustomRings => State != null && State.PendingRingCount > 0;
        public CustomOrbitDrawing CustomDrawing => customDrawing;

        public IOrbitalOwnerAdapter Owner { get; private set; }
        public IOrbitalCombatAdapter Combat { get; private set; }
        public OrbitalRunState State { get; private set; }
        public OrbitalRewardFlowController RewardFlow { get; private set; }
        public OrbitalInteractionPresentation Interaction { get; private set; }
        public IReadOnlyList<OrbitalRingRuntime> Rings => rings;
        public IReadOnlyList<OrbitalModuleRuntime> Modules => modules;
        public OrbitalRingRuntime SelectedRing => selectedRing;
        public bool IsInitialized => initialized;
        public OrbitalPathGeometry Geometry { get; private set; } = OrbitalPathGeometry.Circle;
        private CharacterData boundCharacter;
        public Vector2 PresentationExtents
        {
            get
            {
                if (Rig!=null) return Vector2.one*Rig.PresentationRadius;
                Vector2 extents = Vector2.zero;
                foreach (var ring in rings)
                    if (ring.IsActive) extents = Vector2.Max(extents, ring.Geometry.Extents(ring.Radius));
                foreach (var module in modules)
                    if (module.CurrentMount != null && module.CurrentMount.Ring.IsActive)
                        extents = Vector2.Max(extents, module.CurrentMount.Ring.Geometry.Extents(module.CurrentMount.Ring.Radius) + Vector2.one * module.PresentationReach);
                return extents;
            }
        }
        // Transient module previews, drag and interaction lines share this authored parent.
        internal Transform RuntimeRoot => authoredView.InteractionRoot;
        public bool IsRunEnded => runStateManager != null && runStateManager.IsRunEnded;
        internal Material VisualMaterial => lineMaterial;
        internal bool IsDebugPlacementActive => placementStep != PlacementStep.None;
        internal bool IsRelocating => relocation != null && relocation.IsDragging;
        public string PlacementStatus => placementStep switch
        {
            PlacementStep.Ring => $"{pendingKind}: CLICK RING",
            PlacementStep.Mount => $"{pendingKind}: CLICK FREE MOUNT",
            _ => "READY"
        };

        public static OrbitalStationRuntime Ensure(GameObject player, CharacterData character = null, bool segmentedOrbit = false, bool telekineticRig = false)
        {
            if (player == null)
                return null;
            OrbitalStationRuntime station = player.GetComponentInChildren<OrbitalStationRuntime>(true);
            if (station == null)
            {
                var config = OrbitalPresentationConfig.Active;
                if (config == null || config.StationPrefab == null)
                { Debug.LogError("[OrbitalStation] required authored station prefab is missing", player); return null; }
                station = Instantiate(config.StationPrefab, player.transform, false).GetComponent<OrbitalStationRuntime>();
                if (station == null) { Debug.LogError("[OrbitalStation] authored station owner is missing", player); return null; }
            }
            station.boundPlayer = player;
            station.segmentedOrbit = segmentedOrbit;
            station.telekineticRig = telekineticRig;
            if (!station.initialized) station.boundCharacter = character;
            station.Initialize();
            return station;
        }

        public static OrbitalStationRuntime CreateFromState(
            GameObject player, OrbitalRunState state)
        {
            if (player == null || state == null)
                return null;
            RunStateManager manager = RunStateManager.EnsureExists();
            if (!ReferenceEquals(manager.OrbitalStationState, state))
            {
                Debug.LogWarning(
                    "[OrbitalStation] Restore rejected: state is not owned by current RunStateManager.");
                return null;
            }
            return Ensure(player);
        }

        public void Initialize()
        {
            if (initialized || restoreFailed)
                return;
            runStateManager = RunStateManager.EnsureExists();
            if (!runStateManager.TryGetOrbitalRunState(out OrbitalRunState state, out string error))
            {
                FailRestore(error);
                return;
            }
            State = state;
            if (segmentedOrbit) State.EnableSegmentedOrbit();
            if (telekineticRig) State.EnableTelekineticRig();
            State.ApplyProductionWeaponAvailability(segmentedOrbit);
            try
            {
                if (!OrbitalPresentationConfig.TryGetRequired(out var config, out error))
                {
                    FailRestore(error);
                    return;
                }
                var character = boundCharacter != null ? boundCharacter : runStateManager.SelectedCharacter;
                if (!TryResolveCharacterGeometry(character, config, out OrbitalPathGeometry geometry, out error))
                {
                    FailRestore(error);
                    return;
                }
                Geometry = UsesSegmentedOrbit ? OrbitalPathGeometry.Circle : geometry;
                authoredView = GetComponent<OrbitalStationView>();
                if (authoredView == null || !authoredView.IsValid)
                { FailRestore("required authored station references are missing"); return; }
                tearingDown = false;
                runtimeRoot = authoredView.transform;
                sharedSprite = config.PixelSprite;
                sharedCircleSprite = config.CircleSprite;
                lineMaterial = config.VisualMaterial;
                Owner = new ProductionOrbitalOwnerAdapter(boundPlayer != null ? boundPlayer : gameObject);
                Combat = new ProductionOrbitalCombatAdapter(authoredView.EffectsRoot, sharedSprite);
                ((ProductionOrbitalCombatAdapter)Combat).ProjectileVisualImpact = (point, direction, color, kind) =>
                {
                    Vector2 side = new(-direction.y, direction.x);
                    float size = config.ProjectileImpactSize;
                    float life = config.ProjectileImpactDuration;
                    Color strike = Color.Lerp(color, Color.white, config.ProjectileImpactWhitening);
                    OrbitalFlashFamily family = kind switch
                    {
                        OrbitalModuleKind.Pistol => OrbitalFlashFamily.ImpactPistol,
                        OrbitalModuleKind.Shotgun => OrbitalFlashFamily.ImpactShotgun,
                        OrbitalModuleKind.Sniper => OrbitalFlashFamily.ImpactSniper,
                        _ => OrbitalFlashFamily.Impact
                    };
                    // Use the same bounded pool without changing body or physics recoil.
                    FlashLink(point - side * size, point + side * size, strike, life, family);
                    FlashLink(point - direction * size, point + direction * size * .45f, strike, life, family);
                    FlashLink(point, point - direction * size + side * size * .7f, strike, life * .8f, family);
                    FlashLink(point, point - direction * size - side * size * .7f, strike, life * .8f, family);
                    FlashLink(point - side * size * .3f, point + side * size * .3f,
                        Color.Lerp(color, Color.white, .75f), life * .45f, family);
                };
                ((ProductionOrbitalCombatAdapter)Combat).ChargedLineVisualImpact = (point, direction) =>
                {
                    Vector2 side = new(-direction.y, direction.x);
                    FlashLink(point - side * .24f, point + side * .24f, new Color(.25f, .75f, 1.7f, .8f), .08f,
                        OrbitalFlashFamily.ImpactSniper, 3f);
                    FlashLink(point - direction * .15f, point + direction * .15f, new Color(1.8f, 2f, 2.3f, 1f), .055f,
                        OrbitalFlashFamily.ImpactSniper, 1.3f, 1);
                    FlashLink(point - side * .1f, point + side * .1f, Color.white, .045f,
                        OrbitalFlashFamily.ImpactSniper, 1f, 1);
                };
                for (int i = 0; i < config.FlashPoolCapacity; i++) idleFlashes.Push(CreateFlashLine());
                InputOwner = authoredView.Input;
                InputOwner.Bind(this);
                Interaction = authoredView.Presentation;
                Interaction.Bind(this);
                RewardFlow = authoredView.Rewards;
                RewardFlow.Bind(this);
                relocation = UsesSegmentedOrbit ? null : authoredView.Relocation;
                relocation?.Bind(this);
                string restoreError=null;
                if (!UsesTelekineticRig && !BuildPresentationFromState(out restoreError))
                {
                    FailRestore(restoreError);
                    return;
                }
                if (UsesTelekineticRig)
                {
                    if (config.TelekineticRigPrefab==null) throw new System.InvalidOperationException("Authored TelekineticRig prefab is missing");
                    Rig=Instantiate(config.TelekineticRigPrefab,transform,false);
                    Rig.Bind(this, character);
                }
                bulletTime.SetCapacityMultiplier(UsesTelekineticRig && State.Telekinetic?.HasPermanentField == true
                    ? character?.bulletTimeCapacityMultiplier ?? 1f : 1f);
                initialized = true;
                if (UsesSegmentedOrbit) LevelAnomalyController.Instance?.UseSegmentedOrbitAnomalies();
                authoredView.CenterShift.Bind(this);
                runStateManager.RegisterSceneCleanup(Teardown);
                enabled = true;
                InputOwner.enabled = true;
                Interaction.enabled = true;
                RewardFlow.enabled = true;
                authoredView.Relocation.enabled = !UsesSegmentedOrbit;
                gameObject.SetActive(true);
            }
            catch (System.Exception exception)
            {
                FailRestore($"presentation exception {exception.GetType().Name}: {exception.Message}");
            }
        }

        private void FailRestore(string reason)
        {
            if (restoreFailed)
                return;
            restoreFailed = true;
            initialized = false;
            enabled = false;
            StopAllCoroutines();
            // Cancel staged presentation before disabling; cancellation never mutates run state.
            OrbitalRewardFlowController reward = GetComponent<OrbitalRewardFlowController>();
            reward?.AbortForRestoreFailure();
            if (reward != null) reward.enabled = false;
            relocation = GetComponent<OrbitalRelocationController>();
            Interaction = GetComponent<OrbitalInteractionPresentation>();
            if (relocation != null) relocation.enabled = false;
            if (Interaction != null) Interaction.enabled = false;
            Teardown();
            gameObject.SetActive(false);
            // Retain the authoritative reference for diagnostics and existing operation callers.
            State = runStateManager?.OrbitalStationState;
            Debug.LogError($"[OrbitalStation] operation=restore RunId={runStateManager?.OrbitalStationState?.RunId.ToString() ?? "missing"} " +
                $"scene={gameObject.scene.name} component={nameof(OrbitalStationRuntime)} reason={reason}", this);
        }

        private bool TryResolveCharacterGeometry(
            CharacterData character,
            OrbitalPresentationConfig config,
            out OrbitalPathGeometry geometry,
            out string error)
        {
            geometry = null;
            if (character == null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                Debug.LogWarning(
                    "[OrbitalStation] Development fallback: missing CharacterData, using Circle geometry.",
                    this);
                geometry = OrbitalPathGeometry.Circle;
                error = null;
                return true;
#else
                error = "production CharacterData is missing; cannot resolve ORBITAL path";
                return false;
#endif
            }

            if (OrbitalPathGeometryResolver.Default.TryResolve(
                    character.orbitalPath, config, out geometry, out error))
                return true;
            error = $"{error} on CharacterData '{character.name}'";
            return false;
        }

        private void Update()
        {
            if (!initialized || tearingDown)
                return;
            // Interface-backed adapters are intentionally scene-local and are
            // not serialized. A development hot reload must fail closed.
            if (Owner == null || Combat == null)
            {
                Teardown();
                return;
            }
            if (Owner.IsDead)
            {
                Teardown();
                return;
            }
            if (!UsesSegmentedOrbit) UpdateCustomDrawing();
            authoredView.CenterShift.Refresh();
            if (HasPendingCustomRings) { ReleaseBulletTime(); return; }
            if (UsesTelekineticRig)
            {
                // deltaTime reflects the previous Shift blend. Consume it before setting next frame's scale.
                Vector2? cursor = null;
                var camera = InputOwner.PointerCamera;
                if (Application.isFocused && camera != null && !InputOwner.IsGameplayPointerBlocked)
                {
                    Vector3 screen = Input.mousePosition;
                    if (camera.pixelRect.Contains(screen))
                    {
                        screen.z = Owner.Transform.position.z - camera.transform.position.z;
                        cursor = camera.ScreenToWorldPoint(screen);
                    }
                }
#if UNITY_EDITOR
                if (TestRigAimWorld is Vector2 aim) cursor = aim;
#endif
                // Queued nonmodal loot keeps control. A modal interaction stops combat and aiming.
                bool allowed = Owner.CanControl && !IsRunEnded && Time.timeScale > 0 && InputOwner.IsIdle &&
                    !InputOwner.IsGameplayInputBlocked && !InputOwner.IsChoosingReward;
                directedPointer = allowed ? cursor : null;
                directedPointerFrame = Time.frameCount;
                Rig.TickDirected(Time.deltaTime, cursor, allowed);
                UpdateRightMouse(Time.unscaledDeltaTime);
                UpdateFlashes(); return;
            }
            UpdateRightMouse(Time.unscaledDeltaTime);
            TickOrbitAnomaly(Time.deltaTime);
            if (UsesSegmentedOrbit)
                TickManualRotation(Time.deltaTime, Input.GetKey(KeyCode.Q), Input.GetKey(KeyCode.E),
                    Application.isFocused && Owner.CanControl && !IsRunEnded && Time.timeScale > 0f &&
                    InputOwner.IsIdle && InputOwner.CanUseDebugPlacement);
            TickStation(Time.deltaTime);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!UsesSegmentedOrbit) HandlePlacementInput();
#endif
        }

        // Shared production step, also exercised by deterministic combat QA.
        private void UpdateRightMouse(float deltaTime)
        {
            bool canInput = Application.isFocused && Owner.CanControl &&
                (runStateManager == null || !runStateManager.IsRunEnded) &&
                Time.timeScale > 0f && InputOwner != null &&
                InputOwner.CanUseDebugPlacement && InputOwner.IsIdle &&
                !IsDebugPlacementActive;
            bool rawHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            rawHeld |= DebugBulletTimeHeld;
#endif
            bool held = canInput && rawHeld;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (LabShiftInput != null) held = LabShiftInput(deltaTime, rawHeld, canInput);
#endif
            TickRightMouse(deltaTime, held, false);
        }

        private void TickRightMouse(float deltaTime, bool held, bool pressed)
        {
            // Production Shift has one meaning; legacy RMB modes belong to the labs.
            if (UsesSegmentedOrbit)
            {
                bool productionSuspended = Time.timeScale <= 0f || SceneTransitionOverlay.IsTransitioning ||
                    InputOwner == null || !InputOwner.IsIdle;
                bulletTime.Tick(held, productionSuspended ? 0f : deltaTime);
                InputOwner?.TickBulletTime(bulletTime.IsActive, bulletTime, deltaTime);
                return;
            }
            float gameplayDeltaTime = deltaTime * Time.timeScale;
            for (int i = repulsedEnemies.Count - 1; i >= 0; i--)
            {
                var item = repulsedEnemies[i];
                item.velocity = Vector2.MoveTowards(item.velocity, Vector2.zero, 24f * gameplayDeltaTime);
                if (item.movement == null || !item.movement.isActiveAndEnabled || item.velocity == Vector2.zero)
                {
                    if (item.movement != null) item.movement.RemoveAnomalyExternalVelocity(this);
                    repulsedEnemies.RemoveAt(i);
                    continue;
                }
                item.movement.SetAnomalyExternalVelocity(this, item.velocity);
                repulsedEnemies[i] = item;
            }
            bool suspended = Time.timeScale <= 0f || SceneTransitionOverlay.IsTransitioning ||
                InputOwner == null || !InputOwner.IsIdle;
            bulletTime.Tick(held && RightMouseMode == RmbMode.BulletTime,
                suspended ? 0f : deltaTime);
            InputOwner?.TickBulletTime(bulletTime.IsActive, bulletTime, deltaTime);
            repulseCooldown = Mathf.Max(0f, repulseCooldown - gameplayDeltaTime);
            if (pressed && RightMouseMode == RmbMode.ReverseRotation)
            {
                rotationSign *= -1;
                foreach (var ring in rings) ring.PulseVisual();
            }
            foreach (var ring in rings)
            {
                ring.RuntimeDirectionMultiplier = rotationSign;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (DebugRotationPaused) ring.RuntimeDirectionMultiplier = 0;
#endif
            }
            if (pressed && RightMouseMode == RmbMode.Repulse && repulseCooldown <= 0f)
            {
                repulseCooldown = RepulseCooldown;
                Vector2 origin = Owner.Transform.position;
                foreach (var enemy in Combat.FindNearestMany(origin, RepulseRadius, int.MaxValue))
                {
                    Vector2 away = (Vector2)enemy.transform.position - origin;
                    var movement = enemy.GetComponent<EnemyMovement>();
                    if (movement == null) continue;
                    Vector2 velocity = (away.sqrMagnitude > 0.0001f ? away.normalized : Vector2.up) * RepulseForce;
                    movement.SetAnomalyExternalVelocity(this, velocity);
                    repulsedEnemies.Add((movement, velocity));
                }
                if (repulseRing == null)
                {
                    var go = new GameObject("RMB Repulse FX");
                    go.transform.SetParent(authoredView.EffectsRoot, false);
                    repulseRing = go.AddComponent<LineRenderer>();
                    repulseRing.sharedMaterial = lineMaterial;
                    repulseRing.useWorldSpace = true;
                    repulseRing.loop = true;
                    repulseRing.positionCount = 64;
                    repulseRing.widthMultiplier = 0.045f;
                    repulseRing.sortingLayerName = "Player";
                    repulseRing.sortingOrder = 15;
                }
                repulseAge = 0f;
                repulseRing.transform.position = origin;
            }
            if (repulseRing != null)
            {
                repulseAge += gameplayDeltaTime;
                float t = Mathf.Clamp01(repulseAge / 0.25f);
                repulseRing.enabled = t < 1f;
                Color color = new Color(0.4f, 0.9f, 1f, 1f - t);
                repulseRing.startColor = repulseRing.endColor = color;
                for (int i = 0; i < 64; i++)
                {
                    float angle = i * Mathf.PI * 2f / 64f;
                    repulseRing.SetPosition(i, repulseRing.transform.position +
                        new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) *
                        Mathf.Lerp(0.25f, RepulseRadius, t));
                }
            }
        }

        private void ReleaseBulletTime()
        {
            bulletTime.Release();
            InputOwner?.ReleaseBulletTime();
        }

        private void TickStation(float deltaTime)
        {
            for (int i = 0; i < rings.Count; i++)
            {
                rings[i].SetActive(State.IsRingActive(rings[i].State), InputOwner.IsConstructing);
                rings[i].Tick(deltaTime);
            }
            for (int i = 0; i < modules.Count; i++)
                if (!UsesSegmentedOrbit || modules[i].CurrentMount != null && modules[i].CurrentMount.Ring.IsActive)
                    modules[i].Tick(deltaTime);
            Combat.Tick(deltaTime);
            if (!UsesSegmentedOrbit) UpdateLinkNodes(deltaTime);
            UpdateFlashes();
        }

        // Shared with Segmented Orbit in the lab; exhaustion stops only angular motion.
        public void TickManualRotation(float deltaTime, bool counterClockwise, bool clockwise, bool allowed,
            float capacity = 100f, float speed = 90f, float drain = 25f, float recovery = 12f)
        {
            if (!allowed || deltaTime <= 0f) return;
            speed *= OrbitRotationSpeedFactor;
            drain *= OrbitRotationDrainFactor;
            State.RotationEnergy = Mathf.Clamp(State.RotationEnergy, 0f, capacity);
            if (!counterClockwise && !clockwise)
            {
                State.RotationEnergy = Mathf.Min(capacity, State.RotationEnergy + recovery * deltaTime);
                return;
            }
            if (counterClockwise == clockwise || State.RotationEnergy <= 0f) return;
            float duration = drain > 0f ? Mathf.Min(deltaTime, State.RotationEnergy / drain) : deltaTime;
            State.RotationEnergy = Mathf.Max(0f, State.RotationEnergy - drain * deltaTime);
            float angle = speed * duration * (counterClockwise ? 1f : -1f);
            foreach (var ring in rings)
            {
                ring.State.CurrentPhase = Mathf.Repeat(ring.Phase + angle, 360f);
                ring.Tick(0f);
            }
        }

        public OrbitalRingState AddRing()
        {
            OrbitalRingState ring = State != null &&
                State.TryAddRing(out OrbitalRingState added, out _) ? added : null;
            if (ring == null) return null;
            if (UsesSegmentedOrbit)
                SyncCommitted("UnlockOrbit", ring.StableRingId, 0, () => SelectRing(RequireRing(ring.StableRingId)));
            else if (!State.IsPending(ring))
                SyncCommitted("AddRing", ring.StableRingId, 0, () => SelectRing(CreateRingPresentation(ring, true)));
            return ring;
        }

        private void UpdateCustomDrawing()
        {
            if (SceneTransitionOverlay.IsTransitioning)
            {
                if (drawingRingId != 0) EndCustomDrawing();
                return;
            }
            if (!HasPendingCustomRings) return;
            if (customDrawing == null)
            {
                var prefab = OrbitalPresentationConfig.Active.CustomDrawingPrefab;
                if (prefab == null) throw new System.InvalidOperationException("Custom orbit drawing prefab is not authored.");
                customDrawing = Instantiate(prefab, authoredView.InteractionRoot, false);
                customDrawing.Player = Owner.Transform.GetComponent<CharacterMovement2D>();
                customDrawing.OrbitRoot = Owner.Transform;
                customDrawing.DrawingCamera = InputOwner.PointerCamera;
                drawCameraRig = customDrawing.DrawingCamera.GetComponentInParent<CameraFollow>();
                customDrawing.Confirmed += path => ConfirmCustomRing(path);
            }
            if (drawingRingId == 0)
            {
                InputOwner.BeginCustomDraw();
                drawingRingId = State.NextPendingRing.StableRingId;
                customDrawing.gameObject.SetActive(true);
                customDrawing.Clear();
                if (drawCameraRig != null)
                    drawCameraRig.BeginWorldBoundsFocus(this, Owner.Transform.position,
                        customDrawing.MaxDrawRadius * 1.65f / Mathf.Min(1f, customDrawing.DrawingCamera.aspect));
            }
            Time.timeScale = 0f;
            customDrawing.ProgressLabel = string.Format(LocalizationService.EnsureExists().Get("orbit.draw.progress"), drawnInBatch + 1, drawnInBatch + State.PendingRingCount);
            Interaction.ClearHint();
        }

        public bool ConfirmCustomRing(CustomOrbitPath path)
        {
            if (!initialized || drawingRingId == 0 ||
                !State.TrySetCustomPath(drawingRingId, path, customDrawing.MaxDrawRadius, out _)) return false;
            var state = State.FindRing(drawingRingId);
            SyncCommitted("FinalizeCustomRing", drawingRingId, 0, () =>
            {
                var ring = CreateRingPresentation(state);
                foreach (var module in State.Modules.Where(m => m.StableRingId == state.StableRingId))
                    if (!InstallModulePresentation(ring.Mounts[module.MountIndex], module))
                        throw new System.InvalidOperationException("Pending ring module presentation failed.");
                SelectRing(ring);
            });
            drawingRingId = 0;
            drawnInBatch++;
            customDrawing.gameObject.SetActive(false);
            if (!HasPendingCustomRings)
            {
                drawnInBatch = 0;
                EndCustomDrawing();
                CustomDrawingCompleted?.Invoke();
            }
            return true;
        }

        public event System.Action CustomDrawingCompleted;

        private void EndCustomDrawing()
        {
            if (customDrawing != null) customDrawing.gameObject.SetActive(false);
            if (drawCameraRig != null) drawCameraRig.EndWorldBoundsFocus(this);
            InputOwner?.EndCustomDraw();
            Interaction?.ClearHint();
            drawingRingId = 0;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public OrbitalRingState DebugAddRingBeyondCap()
        {
            OrbitalRingState ring = State?.DebugAddRingBeyondCap();
            if (ring == null) return null;
            if (!State.IsPending(ring))
                SyncCommitted("DebugAddRingBeyondCap", ring.StableRingId, 0, () => SelectRing(CreateRingPresentation(ring, true)));
            return ring;
        }
#endif

        public void BeginModulePlacement(OrbitalModuleKind kind)
        {
            if (!initialized || InputOwner == null || !InputOwner.CanQueueDebugPlacement)
                return;
            pendingKind = kind;
            placementStep = PlacementStep.Ring;
            placementRing = null;
            Debug.Log($"[OrbitalStation] Placement {kind}: click a ring, then a free mount.", this);
        }

        public void UpgradeSelectedRingSpeed()
        {
            if (selectedRing != null)
                UpgradeRingSpeed(selectedRing.RingId);
        }

        public void UpgradeSelectedRingPower()
        {
            if (selectedRing != null)
                UpgradeRingPower(selectedRing.RingId);
        }

        public bool UpgradeRingSpeed(int stableRingId)
        {
            if (State == null || !State.TryUpgradeRingSpeed(stableRingId, out _)) return false;
            SyncCommitted("RingSpeed", stableRingId, 0, () => SelectRing(RequireRing(stableRingId)));
            return true;
        }

        public bool UpgradeRingPower(int stableRingId)
        {
            if (State == null || !State.TryUpgradeRingDamage(stableRingId, out _)) return false;
            SyncCommitted("RingPower", stableRingId, 0, () => SelectRing(RequireRing(stableRingId)));
            return true;
        }

        public void AddMount()
        {
            if (selectedRing == null)
                return;
            if (!AddMount(selectedRing.RingId, out string error))
            {
                Debug.LogWarning($"[OrbitalRunState] AddMount: {error}", this);
            }
        }

        public bool AddMount(int stableRingId, out string error)
        {
            error = null;
            if (State == null)
            {
                error = "state is missing";
                return false;
            }
            if (!State.TryAddMount(stableRingId, out error))
                return false;
            SyncCommitted("AddMount", stableRingId, 0, () =>
            {
                if (UsesSegmentedOrbit) return;
                OrbitalRingRuntime ring = RequireRing(stableRingId);
                if (ring.Mounts.Count != ring.State.MountCount - 1)
                    throw new System.InvalidOperationException("mount cache does not match pre-commit capacity");
                ring.AddMount(runtimeRoot, sharedCircleSprite);
            });
            return true;
        }

        public bool UpgradeRingCapacity(int stableRingId)
        {
            if (State == null || !State.TryIncreaseCapacity(stableRingId, out _)) return false;
            SyncCommitted("RingCapacity", stableRingId, 0, () => SelectRing(RequireRing(stableRingId)));
            return true;
        }


        public bool UpgradeLinkMatrix()
        {
            if (State == null || !State.TryUpgradeLinkMatrix(out _))
                return false;
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public enum GrowthPreset { Beginning, Mid, Final }

        public void ApplyPresetStart() => DebugApplyGrowthPreset(GrowthPreset.Beginning);

        public void ApplyPresetMid() => DebugApplyGrowthPreset(GrowthPreset.Mid);

        public void ApplyPresetFinal() => DebugApplyGrowthPreset(GrowthPreset.Final);

        // Explicit dev reset only. Build authoritative state with production operations,
        // then restore authored presentation once; no rewards, levels or camera overrides.
        public bool DebugApplyGrowthPreset(GrowthPreset preset)
        {
            if (runStateManager == null || !System.Enum.IsDefined(typeof(GrowthPreset), preset) ||
                (InputOwner != null && !InputOwner.IsRewardQueueIdle))
                return false;

            bool production = UsesSegmentedOrbit;
            if (production && preset != GrowthPreset.Beginning) return false;
            Teardown();
            OrbitalRunState state = runStateManager.DebugResetOrbitalRunState();
            if (production)
            {
                state.EnableSegmentedOrbit();
                return RebuildRuntimeFromState();
            }
            int ringCount = preset == GrowthPreset.Beginning ? 1 :
                preset == GrowthPreset.Mid ? 4 : 8;
            while (state.Rings.Count < ringCount)
                if (!state.TryAddRing(out _, out _))
                    throw new System.InvalidOperationException("Growth preset: AddRing rejected");

            if (ringCount > 1)
                foreach (var ring in state.Rings)
                    while (ring.MountCount < ring.MountCapacity) state.TryAddMount(ring.StableRingId, out _);

            void Install(int ringOrder, int mount, OrbitalModuleKind kind)
            {
                if (!state.TryInstallModule(kind, state.Rings[ringOrder].StableRingId, mount, out _, out _))
                    throw new System.InvalidOperationException($"Growth preset: {kind} at {ringOrder}:{mount} rejected");
            }
            void Link(int ringA, int mountA, int ringB, int mountB)
            {
                if (!state.TryInstallLinkPair(state.Rings[ringA].StableRingId, mountA,
                        state.Rings[ringB].StableRingId, mountB, out _, out _, out string error))
                    throw new System.InvalidOperationException($"Growth preset: Link pair rejected: {error}");
            }

            if (ringCount >= 4)
            {
                Install(0, 2, OrbitalModuleKind.Saw);
                Install(1, 1, OrbitalModuleKind.Shotgun);
                Install(2, 2, OrbitalModuleKind.ArcEmitter);
                Install(2, 0, OrbitalModuleKind.Pistol);
                Install(3, 0, OrbitalModuleKind.Saw);
                Link(1, 0, 3, 2);
            }
            if (ringCount == 8)
            {
                Install(4, 1, OrbitalModuleKind.ArcEmitter);
                Install(4, 2, OrbitalModuleKind.Shotgun);
                Install(5, 0, OrbitalModuleKind.Saw);
                Install(6, 1, OrbitalModuleKind.Pistol);
                Install(6, 0, OrbitalModuleKind.ArcEmitter);
                Install(7, 2, OrbitalModuleKind.Shotgun);
                Link(5, 2, 7, 1);
            }
            return RebuildRuntimeFromState();
        }

        public void ApplyReadabilityTestPreset()
        {
            if (UsesSegmentedOrbit) return;
            ApplyPresetStart();
            OrbitalRingState second = AddRing();
            OrbitalRingState third = AddRing();
            foreach (var ring in rings)
                while (ring.MountCount < ring.MountCapacity) AddMount(ring.RingId, out _);
            InstallModule(OrbitalModuleKind.LinkNode, rings[0].RingId, 1, out _);
            InstallModule(OrbitalModuleKind.LinkNode, second.StableRingId, 0, out _);
            InstallModule(OrbitalModuleKind.Saw, second.StableRingId, 1, out _);
            InstallModule(OrbitalModuleKind.Shotgun, third.StableRingId, 0, out _);
            InstallModule(OrbitalModuleKind.ArcEmitter, third.StableRingId, 1, out _);
            if (InputOwner.PointerCamera != null && InputOwner.PointerCamera.orthographic)
                InputOwner.PointerCamera.orthographicSize = 8.1f;
        }

#endif

        internal GameObject CreatePixelVisual(string name, Color color,
            Vector2 scale, int sortingOrder)
            => CreateSpriteVisual(name, color, scale, sortingOrder, sharedSprite);

        internal GameObject CreateCircleVisual(string name, Color color,
            Vector2 scale, int sortingOrder)
            => CreateSpriteVisual(name, color, scale, sortingOrder, sharedCircleSprite);

        private GameObject CreateSpriteVisual(string name, Color color,
            Vector2 scale, int sortingOrder, Sprite sprite)
        {
            GameObject visual = new(name);
            visual.transform.SetParent(runtimeRoot != null ? runtimeRoot : transform, false);
            visual.transform.localScale = new Vector3(scale.x, scale.y, 1f);
            SpriteRenderer renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = color;
            renderer.sortingLayerName = "Player";
            renderer.sortingOrder = sortingOrder;
            return visual;
        }

        public GameObject CreateModuleVisual(string name, Color color, Vector2 scale) =>
            CreatePixelVisual(name, color, scale, 14);

        public void FlashLink(Vector2 from, Vector2 to, Color color, float life,
            OrbitalFlashFamily family = OrbitalFlashFamily.Other, float widthScale = 1f, int sortingOffset = 0)
        {
            if (!initialized || idleFlashes.Count == 0)
                return;
            LineRenderer line = idleFlashes.Pop();
            line.sortingOrder = OrbitalPresentationConfig.Active.EnergyLinePrefab.sortingOrder + sortingOffset;
            line.enabled = true;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            var style = OrbitalPresentationConfig.Active.GetFlashStyle(family);
            line.startColor = line.endColor = style.ApplyColor(color);
            float width = OrbitalPresentationConfig.Active.EnergyLinePrefab.widthMultiplier * Mathf.Max(.01f, widthScale);
            line.widthMultiplier = width * style.Width;
            flashes.Add((line, color, Time.time, Time.time + life, family, width));
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void ClearLabFlashes()
        {
            foreach (var item in flashes) { item.line.enabled = false; idleFlashes.Push(item.line); }
            flashes.Clear();
        }
#endif

        private LineRenderer CreateFlashLine()
        {
            LineRenderer line = Instantiate(OrbitalPresentationConfig.Active.EnergyLinePrefab,
                authoredView.EffectsRoot, false);
            line.enabled = false;
            return line;
        }





        public OrbitalInteractionController InputOwner { get; private set; }

        public void Teardown()
        {
            Rig?.Release();
            if (Rig!=null) Destroy(Rig.gameObject);
            Rig=null;
            ResetOrbitAnomaly(); orbitAnomalyRandom = null;
            runStateManager?.UnregisterSceneCleanup(Teardown);
            ReleaseBulletTime();
            bulletTime.Reset();
            if (tearingDown)
                return;
            tearingDown = true;
            EndCustomDrawing();
            if (customDrawing != null) Destroy(customDrawing.gameObject);
            customDrawing = null;
            drawnInBatch = 0;
            foreach (var item in repulsedEnemies)
                if (item.movement != null) item.movement.RemoveAnomalyExternalVelocity(this);
            repulsedEnemies.Clear();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LabInputSuspended?.Invoke();
            LabShiftInput = null;
            LabInputSuspended = null;
            DebugBulletTimeHeld = DebugRotationPaused = false;
#if UNITY_EDITOR
            TestRigTurn = null;
            TestRigAimWorld = null;
#endif
#endif
            rotationSign = 1;
            repulseCooldown = 0f;
            if (repulseRing != null) Destroy(repulseRing.gameObject);
            repulseRing = null;
            RewardFlow?.CancelForSceneTransition();
            authoredView?.CenterShift?.Unbind();
            initialized = false;
            relocation?.CancelDrag("station teardown");
            Interaction?.Release();
            InputOwner?.Bind(null);
            InputOwner = null;
            placementStep = PlacementStep.None;
            for (int i = 0; i < rings.Count; i++)
                rings[i].Teardown();
            rings.Clear();
            modules.Clear();
            Combat?.Teardown();
            for (int i = 0; i < flashes.Count; i++)
                if (flashes[i].line != null)
                    Destroy(flashes[i].line.gameObject);
            flashes.Clear();
            while (idleFlashes.Count > 0) Destroy(idleFlashes.Pop().gameObject);
            foreach (LineRenderer line in linkLines.Values)
                if (line != null) Destroy(line.gameObject);
            linkLines.Clear();
            activeLinkPairs.Clear();
            staleLinkPairs.Clear();
            resolvedLinkPairs.Clear();
            resolvedLinkRevision = -1;
            runtimeRoot = null;
            lineMaterial = null;
            sharedSprite = null;
            sharedCircleSprite = null;
            Combat = null;
            Owner = null;
            RewardFlow = null;
            Interaction = null;
            relocation = null;
            State = null;
            initialized = false;
            tearingDown = false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void ResetStation()
        {
            ApplyPresetStart();
        }

#endif

        private void InstallFirstFree(OrbitalRingState ring, OrbitalModuleKind kind)
        {
            if (ring == null) return;
            for (int i = 0; i < ring.MountCount; i++)
                if (State.CanInstallModule(kind, ring.StableRingId, i, out _))
                {
                    InstallModule(kind, ring.StableRingId, i, out _);
                    return;
                }
        }

        private bool InstallModule(OrbitalMountRuntime mount, OrbitalModuleKind kind)
        {
            if (mount == null)
                return false;
            return InstallModule(kind, mount.Ring.RingId, mount.MountIndex,
                out _);
        }

        public bool InstallModule(OrbitalModuleKind kind, int stableRingId,
            int mountIndex, out string error)
        {
            error = "state is missing";
            if (State == null || !State.TryInstallModule(kind, stableRingId, mountIndex, out OrbitalModuleState module, out error)) return false;
            error = null;
            SyncCommitted("Install", stableRingId, module.StableModuleId, () =>
            {
                if (!OrbitalPresentationConfig.TryGetRequired(out _, out string reason))
                    throw new System.InvalidOperationException(reason);
                if (!InstallModulePresentation(RequireMount(stableRingId, mountIndex), module))
                    throw new System.InvalidOperationException("module visual attach failed");
            });
            return true;
        }

        public bool InstallLinkPair(int ringA, int mountA, int ringB, int mountB, out string error)
        {
            error = "state is missing";
            if (State == null || !State.TryInstallLinkPair(ringA, mountA, ringB, mountB,
                out var first, out var second, out error)) return false;
            SyncCommitted("InstallLinkPair", ringA, first.StableModuleId, () =>
            {
                if (!OrbitalPresentationConfig.TryGetRequired(out _, out string reason))
                    throw new System.InvalidOperationException(reason);
                if (!InstallModulePresentation(RequireMount(ringA, mountA), first) ||
                    !InstallModulePresentation(RequireMount(ringB, mountB), second))
                    throw new System.InvalidOperationException("Link pair visual attach failed");
            });
            return true;
        }

        private bool InstallModulePresentation(OrbitalMountRuntime mount,
            OrbitalModuleState moduleState)
        {
            if (!OrbitalModuleRuntimeFactory.TryCreate(this, moduleState, out OrbitalModuleRuntime module, out _) ||
                !mount.Attach(module))
            {
                module?.Teardown();
                return false;
            }
            modules.Add(module);
            return true;
        }

        public bool MoveModule(int stableModuleId, int targetRingId,
            int targetMountIndex, out string error)
        {
            error = "state is missing";
            if (State == null || !State.TryMoveModule(stableModuleId, targetRingId, targetMountIndex, out error)) return false;
            SyncCommitted("Move", targetRingId, stableModuleId, () =>
            {
                OrbitalModuleRuntime module = RequireModule(stableModuleId);
                OrbitalMountRuntime target = RequireMount(targetRingId, targetMountIndex);
                if (module.CurrentMount == null) throw new System.InvalidOperationException("source mount cache missing");
                module.CurrentMount.Detach();
                if (!target.Attach(module)) throw new System.InvalidOperationException("target mount cache rejected attach");
                module.CancelPresentationDrag();
            });
            return true;
        }

        public bool RemoveModule(int stableModuleId)
        {
            if (State == null || !State.TryRemoveModule(stableModuleId, out _)) return false;
            SyncCommitted("RemoveModule", 0, stableModuleId, () => RemoveModulePresentation(RequireModule(stableModuleId)));
            return true;
        }

        public float GetModuleDamageMultiplier(int stableModuleId)
        {
            OrbitalModuleState module = State?.Modules.Find(value =>
                value.StableModuleId == stableModuleId);
            return 1f + Mathf.Max(0, module?.DamageLevel ?? 0) * 0.25f;
        }

        public float GetModuleMetaDamageMultiplier(OrbitalModuleKind kind)
        {
            return MetaProgressionManager
                .GetStoredOrbitalModuleDamageMultiplier(kind);
        }

        public bool UpgradeModuleDamage(int stableModuleId)
        {
            if (State == null || !State.TryUpgradeModuleDamage(stableModuleId, out _)) return false;
            SyncCommitted("ModuleUpgrade", 0, stableModuleId, () => RequireModule(stableModuleId).TriggerUpgradePresentation());
            return true;
        }

        public bool SetModuleRewardPresentationVisible(int stableModuleId, bool visible)
        {
            OrbitalModuleRuntime module = modules.Find(value => value.StableModuleId == stableModuleId);
            if (module == null) return false;
            module.SetRewardPresentationVisible(visible);
            return true;
        }

        public bool RemoveRing(int stableRingId, out string error)
        {
            error = "state is missing";
            if (State == null || !State.TryRemoveRing(stableRingId, out error)) return false;
            SyncCommitted("RemoveRing", stableRingId, 0, () =>
            {
                OrbitalRingRuntime ring = RequireRing(stableRingId);
                foreach (OrbitalModuleRuntime module in modules.Where(m => m.CurrentMount?.Ring.RingId == stableRingId).ToArray())
                    RemoveModulePresentation(module);
                ring.Teardown();
                rings.Remove(ring);
                if (selectedRing == ring) SelectRing(rings.FirstOrDefault());
            });
            return true;
        }

        public bool IsMountFree(OrbitalMountRuntime mount) => mount != null && State != null &&
            State.IsMountFree(mount.Ring.RingId, mount.MountIndex);

        private OrbitalRingRuntime RequireRing(int id) => rings.Find(r => r.RingId == id) ??
            throw new System.InvalidOperationException($"ring runtime {id} missing");

        private OrbitalModuleRuntime RequireModule(int id) => modules.Find(m => m.StableModuleId == id) ??
            throw new System.InvalidOperationException($"module runtime {id} missing");

        private OrbitalMountRuntime RequireMount(int ringId, int index)
        {
            OrbitalMountRuntime mount = RequireRing(ringId).Mounts.Find(m => m.MountIndex == index);
            if (mount == null || mount.Transform == null)
                throw new System.InvalidOperationException($"mount runtime {ringId}:{index} missing");
            return mount;
        }

        private void RemoveModulePresentation(OrbitalModuleRuntime module)
        {
            module.CurrentMount?.Detach();
            module.Teardown();
            modules.Remove(module);
        }

        private void SyncCommitted(string operation, int ringId, int moduleId, System.Action sync)
        {
            try
            {
                if (!initialized) throw new System.InvalidOperationException("station presentation is not initialized");
                sync();
                foreach (var ring in rings) ring.SetActive(State.IsRingActive(ring.State), InputOwner.IsConstructing);
            }
            catch (System.Exception exception)
            {
                // Keep the committed data and runtime references. Explicit restore owns full cleanup.
                // Do not disable/cancel an in-flight reward here: its caller must observe the commit.
                restoreFailed = true;
                initialized = false;
                enabled = false;
                string reason = exception.Message;
                try
                {
                    relocation?.CancelDrag("presentation failed");
                    Interaction?.Release();
                }
                catch (System.Exception cleanupError)
                {
                    reason += $"; interaction cleanup failed: {cleanupError.Message}";
                }
                Debug.LogError($"[OrbitalStation] operation={operation} RunId={State?.RunId} ring={ringId} module={moduleId} " +
                    $"state committed; incremental presentation sync failed: {reason}", this);
            }
        }

        public OrbitalRunState CaptureState()
        {
            return State;
        }

        public bool ValidateState(out string error)
        {
            if (State == null)
            {
                error = "state is missing";
                return false;
            }
            return State.Validate(out error);
        }

        public bool RebuildRuntimeFromState(int preferredRingId = 0)
        {
            if (preferredRingId == 0 && selectedRing != null)
                preferredRingId = selectedRing.RingId;
            Teardown();
            restoreFailed = false; // Explicit retry only; Ensure never retries a failed station.
            Initialize();
            OrbitalRingRuntime preferred = rings.Find(value =>
                value.RingId == preferredRingId);
            if (preferred != null)
                SelectRing(preferred);
            return initialized;
        }

        public bool SimulateSectorRestore()
        {
            return RebuildRuntimeFromState();
        }

        private bool BuildPresentationFromState(out string error)
        {
            error = null;
            if (State == null || !State.Validate(out error))
                return false;
            List<OrbitalRingState> ordered = State.Rings
                .OrderBy(value => value.Order).ToList();
            for (int i = 0; i < ordered.Count; i++)
                if (!State.IsPending(ordered[i])) CreateRingPresentation(ordered[i]);
            for (int i = 0; i < State.Modules.Count; i++)
            {
                OrbitalModuleState moduleState = State.Modules[i];
                if (State.IsPending(State.FindRing(moduleState.StableRingId))) continue;
                OrbitalRingRuntime ring = rings.Find(value =>
                    value.RingId == moduleState.StableRingId);
                if (ring == null || moduleState.MountIndex < 0 ||
                    moduleState.MountIndex >= ring.Mounts.Count ||
                    !InstallModulePresentation(
                        ring.Mounts[moduleState.MountIndex], moduleState))
                {
                    error = $"module {moduleState.StableModuleId} presentation failed";
                    return false;
                }
            }
            SelectRing(rings.Count > 0 ? rings[0] : null);
            error = "OK";
            return true;
        }

        private OrbitalRingRuntime CreateRingPresentation(
            OrbitalRingState ringState, bool animateSpawn = false)
        {
            var geometry = Geometry;
            if (ringState.CustomPath != null && ringState.CustomPath.Length > 0)
            {
                if (!CustomOrbitPath.TryRestore(ringState.CustomPath, out var path)) throw new System.InvalidOperationException("Invalid saved custom path.");
                geometry = new OrbitalPathGeometry(path);
            }
            OrbitalRingRuntime ring = new(ringState, authoredView.RingsRoot,
                lineMaterial, sharedCircleSprite, animateSpawn, geometry, UsesSegmentedOrbit,
                State.IsRingActive(ringState));
            rings.Add(ring);
            return ring;
        }

        private void SelectRing(OrbitalRingRuntime ring)
        {
            selectedRing?.SetSelected(false);
            selectedRing = ring;
            selectedRing?.SetSelected(true);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool DebugSelectExistingRing(int id)
        {
            var ring = rings.Find(r => r.RingId == id);
            if (ring == null) return false;
            SelectRing(ring); return true;
        }
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void HandlePlacementInput()
        {
            for (int i = 0; i < Mathf.Min(9, rings.Count); i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    SelectRing(rings[i]);
            if (placementStep == PlacementStep.None || Time.timeScale <= 0f ||
                !Input.GetMouseButtonDown(0) || InputOwner.PointerCamera == null ||
                (InputOwner == null || !InputOwner.CanUseDebugPlacement))
                return;
            Vector3 world3 = InputOwner.PointerCamera.ScreenToWorldPoint(Input.mousePosition);
            Vector2 local = transform.InverseTransformPoint(world3);
            if (placementStep == PlacementStep.Ring)
            {
                placementRing = FindRingAt(local);
                if (placementRing == null)
                    return;
                SelectRing(placementRing);
                placementStep = PlacementStep.Mount;
                return;
            }
            OrbitalMountRuntime mount = FindMountAt(placementRing, world3);
            if (mount == null || !InstallModule(mount, pendingKind))
                return;
            placementStep = PlacementStep.None;
            placementRing = null;
        }
#endif

        private OrbitalRingRuntime FindRingAt(Vector2 local)
        {
            OrbitalRingRuntime best = null;
            float bestDelta = 0.3f;
            for (int i = 0; i < rings.Count; i++)
            {
                float delta = rings[i].Geometry.Distance(local, rings[i].Radius);
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    best = rings[i];
                }
            }
            return best;
        }

        private OrbitalMountRuntime FindMountAt(OrbitalRingRuntime ring,
            Vector2 world)
        {
            if (ring == null)
                return null;
            OrbitalMountRuntime best = null;
            float bestDistance = 0.35f * 0.35f;
            for (int i = 0; i < ring.Mounts.Count; i++)
            {
                OrbitalMountRuntime mount = ring.Mounts[i];
                if (!IsMountFree(mount) || mount.Transform == null)
                    continue;
                float distance = ((Vector2)mount.Transform.position - world).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = mount;
                }
            }
            return best;
        }

        private void UpdateLinkNodes(float deltaTime)
        {
            // Pairing is derived from committed state, not from phase. Preserve state order.
            if (resolvedLinkRevision != State.Revision)
            {
                resolvedLinkPairs.Clear();
                resolvedLinkPairs.AddRange(State.ResolveLinkPairs());
                resolvedLinkRevision = State.Revision;
            }
            activeLinkPairs.Clear();
            foreach (var pair in resolvedLinkPairs)
            {
                OrbitalLinkNodeModule first = null, second = null;
                for (int i = 0; i < modules.Count; i++)
                {
                    if (modules[i].StableModuleId == pair.First) first = modules[i] as OrbitalLinkNodeModule;
                    if (modules[i].StableModuleId == pair.Second) second = modules[i] as OrbitalLinkNodeModule;
                }
                if (first?.CurrentMount == null || second?.CurrentMount == null) continue;
                Vector2 from = first.CurrentMount.Transform.position;
                Vector2 to = second.CurrentMount.Transform.position;
                activeLinkPairs.Add(pair);
                UpdateLinkLine(pair, from, to);
                if (deltaTime <= 0f || first.RuntimeCooldown > 0f)
                    continue;
                float hitWidth = 0.4f * State.ContactSizeMultiplier;
                Vector2 midpoint = (from + to) * 0.5f;
                // The adapter lends its reusable, midpoint-distance-sorted buffer.
                // Filter the whole segment before selecting one target.
                var candidates = Combat.FindNearestMany(midpoint,
                    Vector2.Distance(from, to) * 0.5f + hitWidth, int.MaxValue);
                EnemyHealth target = null;
                foreach (var candidate in candidates)
                {
                    if (DistanceToSegment(candidate.transform.position, from, to) >= hitWidth)
                        continue;
                    target = candidate;
                    break;
                }
                if (target != null)
                {
                    float linkPower = (first.CurrentMount.Ring.PowerMultiplier +
                        second.CurrentMount.Ring.PowerMultiplier) * 0.5f;
                    float matrixPower = 1f + State.LinkMatrixUpgradeLevel * 0.25f;
                    Combat.ApplyDamage(target, 5f * linkPower * matrixPower * State.ContactDamageMultiplier, from);
                    first.RuntimeCooldown = 0.55f;
                }
            }
            ReleaseInactiveLinkLines();
        }

        private void UpdateLinkLine((int First, int Second) pair, Vector2 from, Vector2 to)
        {
            if (!linkLines.TryGetValue(pair, out LineRenderer line) || line == null)
            {
                GameObject linkObject = new("Orbital Link");
                linkObject.transform.SetParent(authoredView.EffectsRoot, true);
                line = linkObject.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthMultiplier = 0.045f;
                line.sharedMaterial = lineMaterial;
                line.sortingLayerName = "Player";
                line.sortingOrder = 13;
                var linkColor = OrbitalRewardIconResolver.ModuleColor(OrbitalModuleKind.LinkNode);
                linkColor.a = .35f;
                line.startColor = line.endColor = linkColor;
                linkLines[pair] = line;
            }
            line.SetPosition(0, from);
            line.SetPosition(1, to);
        }

        private void ReleaseInactiveLinkLines()
        {
            staleLinkPairs.Clear();
            foreach (var entry in linkLines)
                if (!activeLinkPairs.Contains(entry.Key)) staleLinkPairs.Add(entry.Key);
            foreach (var key in staleLinkPairs)
            {
                if (linkLines[key] != null) Destroy(linkLines[key].gameObject);
                linkLines.Remove(key);
            }
        }

        internal void UpdateFlashes()
        {
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                var item = flashes[i];
                var config = OrbitalPresentationConfig.Active;
                var style = config.GetFlashStyle(item.family);
                float duration = (item.expiresAt - item.startedAt) * style.Duration;
                // A new impact must not lose the portion of this frame elapsed
                // before it existed (especially a fast shot on a long frame).
                if (duration > 0f && Time.time < item.startedAt + duration)
                {
                    float age = Mathf.Clamp01((Time.time - item.startedAt) / duration);
                    Color color = style.ApplyColor(item.color);
                    // Keep the initial strike crisp, then leave a short, quiet tail.
                    color.a *= OrbitalFlashStyle.TailOpacity(age, config.FlashTailFade);
                    item.line.startColor = item.line.endColor = color;
                    item.line.widthMultiplier = item.width * style.Width;
                    continue;
                }
                item.line.enabled = false;
                idleFlashes.Push(item.line);
                flashes.RemoveAt(i);
            }
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            if (ab.sqrMagnitude < 0.0001f)
                return Vector2.Distance(point, a);
            float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(point, a + ab * t);
        }

        private void OnDisable()
        {
            ResetOrbitAnomaly();
            ReleaseBulletTime();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LabInputSuspended?.Invoke();
#endif
        }

        private void OnDestroy()
        {
            Teardown();
        }
    }
}
