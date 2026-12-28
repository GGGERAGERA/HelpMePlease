using System.Collections.Generic;
using System.Linq;
using Subject42.Combat.OrbitalStation;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    [DisallowMultipleComponent]
    public sealed partial class TelekineticRig : MonoBehaviour, ITelekineticStructureOwner
    {
        public GameObject PistolVisual, ShotgunVisual, SawVisual, SniperVisual;
        public Material SpriteMaterial;
        public Sprite[] ItemIcons;
        public AudioClip ShotClip, SawClip;
        public TelekineticStructureView StructureView;
        [SerializeField] private TelekineticConstructorPanel constructorPanelPrefab;
        private TelekineticConstructorPanel panelView;
        [Min(.4f)] public float CellSpacing=1.05f;
        [Min(1)] public float RotationSpeed=90, RotationCapacity=100;
        [Min(0)] public float RotationDrain=25, RotationRecovery=12, AutoRotationSpeed=12;
        public TelekineticModuleTuning Modules=new();
        public OrbitalWeaponSettings Pistol, Shotgun, Saw, Sniper;
        public TelekineticBuild Build => station.State.Telekinetic;
        public Transform Construction { get; private set; }
        public bool Editing => station != null && station.InputOwner != null && station.InputOwner.IsConstructing;
        public float Angle => station.State.TelekineticAngle;
        // The production runtime drives the mouse; disabled laboratory stations retain their own controls.
        public bool UsesDirectedAim => station != null && station.isActiveAndEnabled;
        internal float ConstructorHeading(TelekineticItem item) => UsesDirectedAim && item.Kind != TelekineticPart.Saw ? 0f : item.Heading;
        public float RotationEnergy => station.State.RotationEnergy;
        public bool AutoRotate { get => station.State.TelekineticAutoRotate; set => station.State.TelekineticAutoRotate=value; }
        public int ShotsFired { get; private set; }
        public float CombatSeconds { get; private set; }
        private float presentationRadius;
        public float PresentationRadius => presentationRadius+Mathf.Max(0,station.State.ContactSizeMultiplier-1)*Saw.ContactRadius;
        Material ITelekineticStructureOwner.SpriteMaterial => SpriteMaterial;
        float ITelekineticStructureOwner.CellSpacing => CellSpacing;
        private OrbitalStationRuntime station;
        private ProductionOrbitalCombatAdapter combat;
        private AudioSource audioSource;
        private readonly Dictionary<int,GameObject> views=new();
        private float nextContactAudio;
        private bool ready;
        private CharacterMovement2D locomotion;
        private float movementTempo;
        internal bool HasMovementTempo => UsesDirectedAim && station.State?.Telekinetic?.HasPermanentField == true && Character != null && Character.movementFireRateBonus > 0f;
        internal float MovementTempoBonus => HasMovementTempo ? movementTempo * Character.movementFireRateBonus : 0f;
        private float MovementRateMultiplier => 1f + MovementTempoBonus;

        private void TickMovementTempo(float dt)
        {
            if (!Build.HasPermanentField || Character == null || Character.movementFireRateBonus <= 0f)
            {
                movementTempo = 0f;
                return;
            }
            // Use completed physics movement rather than keys held against a wall.
            bool moving = locomotion != null && locomotion.HasMovementInput && locomotion.MeasuredMovementSpeed > .1f;
            movementTempo = Mathf.MoveTowards(movementTempo, moving ? 1f : 0f, dt * (moving ? .5f : 1f));
        }
        private TelekineticItem selected, held;
        private bool heldFromReserve, merging;
        internal bool DirectedWeaponMerge => Build.HasPermanentField || UsesDirectedAim;
        private TelekineticItem mergeKeep, mergeConsume;
        private TelekineticBuild mergeProposal;

        internal CharacterData Character { get; private set; }

        public void Bind(OrbitalStationRuntime owner, CharacterData character)
        {
            Character = character;
            station=owner; combat=(ProductionOrbitalCombatAdapter)owner.Combat;
            BindProjectilePresentation(Pistol, OrbitalModuleKind.Pistol);
            BindProjectilePresentation(Shotgun, OrbitalModuleKind.Shotgun);
            BindProjectilePresentation(Sniper, OrbitalModuleKind.Sniper);
            locomotion = owner.Owner.Transform.GetComponent<CharacterMovement2D>();
            movementTempo = 0f;
            Construction=new GameObject("Telekinetic rig / common phase").transform;
            Construction.SetParent(transform,false);
            audioSource=gameObject.AddComponent<AudioSource>(); audioSource.playOnAwake=false; audioSource.spatialBlend=0;
            StructureView.Bind(this,Construction); BindEffectCallbacks();
            ready=true; SyncViews(); ApplyPose();
        }
        private static void BindProjectilePresentation(OrbitalWeaponSettings profile, OrbitalModuleKind kind)
        {
            // The prefab owns damage, cadence, range and the actual swept hit shape; presentation has one source.
            if (profile == null) return;
            if (profile.SweptBodySizeOverride == Vector2.zero && profile.Presentation != null)
                profile.SweptBodySizeOverride = profile.Presentation.BodySize;
            var authored = OrbitalPresentationConfig.Active.GetWeaponSettings(kind);
            profile.Presentation = authored.Presentation;
            profile.ProjectileVisual = authored.ProjectileVisual;
            profile.Color = authored.Color;
        }

        public void SetEditing(bool value)
        {
            if (value) station.Interaction.OpenConstructor(); else station.Interaction.CloseConstructor();
        }
        public void SetConstructorVisible(bool visible)
        {
            CancelSelection();
            if (visible)
            {
                if (panelView == null) panelView = Instantiate(constructorPanelPrefab);
                panelView.gameObject.SetActive(true);
                var flow = station.RewardFlow;
                var awarded = flow.IsAwaitingConstructor && flow.PendingReward is { } kind
                    ? OrbitalRewardProvider.GetRigPart(kind) : null;
                panelView.Open(this, awarded);
                ResetBoardFeedback();
            }
            else if (panelView != null)
            {
                if (panelView.gameObject.activeSelf) Build.AcknowledgeReserve();
                panelView.gameObject.SetActive(false);
            }
            StructureView.SetCombatVisible(!visible);
        }
        public bool CancelSelection()
        {
            bool had = held != null || selected != null || merging || mergeKeep != null;
            ClearWeaponMerge();
            held = selected = hovered = null;
            preview = null;
            previewTitle = previewEffects = null;
            moving = previewValid = canStowHeld = merging = false;
            return had;
        }

        public bool Place(TelekineticPart kind, Vector2Int p, int turns = 0) =>
            Install(Build.Reserve.FirstOrDefault(item => item.Kind == kind), p, turns);

        private bool Install(TelekineticItem item, Vector2Int p, int turns) =>
            CanEdit && Apply(Build.Install(item, p, turns));

        public bool Move(TelekineticItem item,Vector2Int p,int? turns=null) => CanEdit && Apply(Build.Move(item,p,turns));
        public bool Rotate(TelekineticItem item) => CanEdit && Apply(Build.Rotate(item));

        public bool TurnWeapon(TelekineticItem item, int steps)
        {
            if (UsesDirectedAim || !CanEdit || item == null || !item.IsWeapon || !Build.Items.Contains(item)) return false;
            item.AimSteps = ((item.AimSteps + steps) % 8 + 8) % 8;
            views[item.Id].transform.localRotation = Quaternion.Euler(0, 0, item.Heading);
            return true;
        }

        public bool Remove(TelekineticItem item) => CanEdit && Apply(Build.Stow(item));
        public bool Merge(TelekineticItem keep,TelekineticItem consume) => CanEdit && Apply(Build.Merge(keep,consume));
        private bool CanEdit => ready && station.InputOwner.CanEditConstructor;
        internal void ResetRangeLoadout()
        {
            if (RunStateManager.Instance?.IsFiringRange != true) return;
            CancelSelection();
            combat.ClearProjectiles();
            ClearEffectState();
            Build.ClearRangeInventory();
            Build.Install(Build.Grant(TelekineticPart.Pistol), Vector2Int.right);
            foreach (OrbitalRewardKind kind in System.Enum.GetValues(typeof(OrbitalRewardKind)))
            {
                if (OrbitalRewardProvider.GetRigPart(kind) is not TelekineticPart part ||
                    !OrbitalRewardProvider.IsSupportedByState(kind, station.State) ||
                    !OrbitalRewardProvider.IsUsefulRigReward(kind, Build)) continue;
                int copies = WeaponKind(part) ? (part == TelekineticPart.Pistol ? 3 : 4) : 1;
                for (int i = 0; i < copies; i++) Build.Grant(part);
            }
            Build.AcknowledgeReserve();
            Apply(true);
        }

        private bool Apply(bool changed)
        {
            if (changed)
            {
                // A scheduled echo owns the original world point, direction and attack profile.
                preview = null;
                previewValid = false;
                SyncViews();
                UpdateItemZones();
                ValidatePairs(true);
                if (panelView != null) panelView.Refresh();
            }
            return changed;
        }
        // Legacy laboratory paths keep their historical inputs; production uses directed aim.
        public void Tick(float dt,bool q,bool e,bool allowed) =>
            TickCore(dt, q, e, allowed, false, null);

        public void TickDirected(float dt, Vector2? cursor, bool allowed) =>
            TickCore(dt, false, false, allowed, true, cursor);

        private void TickCore(float dt, bool q, bool e, bool allowed, bool directed, Vector2? cursor)
        {
            if (!ready) return;
            if (station.Owner.IsDead || station.IsRunEnded) { ResetAnomaly(); return; }
            if (!allowed) { previousDiskPose = null; ApplyPose(); return; }
            TickAnomaly(dt);
            if (directed)
            {
                TickMovementTempo(dt);
                if (cursor is Vector2 point)
                {
                    Vector2 forward = point - (Vector2)station.Owner.Transform.position;
                    if (forward.sqrMagnitude > .0001f)
                        station.State.TelekineticAngle = Mathf.Repeat(Vector2.SignedAngle(Vector2.right, forward), 360f);
                }
            }
            else AdvanceRotation(dt,q,e);
            ApplyPose();
            if (directed) ApplyDirectedWeaponPose(cursor);
            UpdateItemZones();
            TickGlitch(dt);
            CombatSeconds+=dt;
            TickEffectTimers();
            TickWeapons(dt, directed); combat.Tick(dt);
        }

        private void ApplyDirectedWeaponPose(Vector2? cursor)
        {
            // Update visible muzzles before attack clocks and zone checks. Physical
            // placement remains unchanged. Sniper aims from its own mount.
            foreach (var item in Build.Items)
            {
                if (!item.IsWeapon || item.Kind == TelekineticPart.Saw) continue;
                if (!views.TryGetValue(item.Id, out var view) || view == null) continue;
                if (item.Kind == TelekineticPart.Sniper)
                {
                    if (cursor is Vector2 point)
                    {
                        Vector2 forward = point - (Vector2)view.transform.position;
                        if (forward.sqrMagnitude > .0001f) view.transform.right = forward;
                    }
                    continue;
                }
                view.transform.localRotation = Quaternion.identity;
            }
        }
        public void AdvanceRotation(float dt,bool q,bool e)
        {
            // Only angular motion and its cost ignore Shift. Recharge and combat use world time.
            float turnTime = Character?.keepRotationDuringBulletTime == true
                ? dt / station.InputOwner.BulletTimeScale : dt;
            float turn=(q?1:0)-(e?1:0);
            float speed=ActiveAnomaly==LocalAnomalyType.Stasis?.5f:1;
            float drain=RotationDrain*(ActiveAnomaly==LocalAnomalyType.Berserk?1.75f:1);
            if (ActiveAnomaly==LocalAnomalyType.Gravity) turn*=Mathf.Cos(anomalyElapsed*2.7f);
            float energy=Mathf.Clamp(RotationEnergy,0,RotationCapacity);
            float delta=0;
            if (q || e)
            {
                if (!Mathf.Approximately(turn,0) && energy>0)
                {
                    float duration=drain>0?Mathf.Min(turnTime,energy/drain):turnTime;
                    delta=turn*RotationSpeed*speed*duration; energy=Mathf.Max(0,energy-drain*turnTime);
                }
            }
            else
            {
                float recovery = RotationRecovery * (Character?.rotationRecoveryMultiplier ?? 1f);
                energy=Mathf.Min(RotationCapacity,energy+recovery*dt);
                if (AutoRotate) delta=AutoRotationSpeed*speed*turnTime;
            }
            station.State.RotationEnergy=energy;
            station.State.TelekineticAngle=Mathf.Repeat(Angle+delta,360);
        }
        private void ApplyPose()
        {
            if (Construction!=null) Construction.rotation=Quaternion.Euler(0,0,Angle);
        }
        public Vector2 DistortCenter(Vector2 offset) => !UsesDirectedAim && ActiveAnomaly==LocalAnomalyType.Gravity
            ? (Vector2)(Quaternion.Euler(0,0,18*Mathf.Sin(anomalyElapsed*2.1f))*offset) : offset;
        public bool HasWeapon => Build.Items.Any(c=>c.IsWeapon);
        private readonly Dictionary<int,SpriteRenderer[]> weaponBodies=new();
        private float DiskRadius => Saw.ContactRadius * station.State.ContactSizeMultiplier;
        public bool HasBodyContact(Vector2 point, float radius)
        {
            if (!ready || radius < 0 || !float.IsFinite(radius) || !float.IsFinite(point.x) || !float.IsFinite(point.y)) return false;
            for (int i = 0; i < Build.Items.Count; i++)
            {
                var item = Build.Items[i];
                if (!weaponBodies.TryGetValue(item.Id, out var bodies)) continue;
                if (item.Kind == TelekineticPart.Saw)
                {
                    // The spinning sprite has transparent corners. Use the same disk as melee hits.
                    float reach = DiskRadius + radius;
                    if ((point - (Vector2)views[item.Id].transform.position).sqrMagnitude > reach * reach) continue;
                    foreach (var body in bodies)
                        if (body != null && body.enabled && body.sprite != null && body.gameObject.activeInHierarchy)
                            return true;
                }
                else
                    foreach (var body in bodies)
                        if (OrbitalBodyContactDetector.IntersectsCircle(body, point, radius)) return true;
            }
            return false;
        }
        public void Release()
        {
            if (!ready) return;
            ResetAnomaly(); ClearEffectState();
            previousDiskPose = null;
            diskCooldowns.Clear();
            diskContacts.Clear();
            EnemyHealth.Despawned -= ForgetTarget;
            combat.ProjectileSpawned-=CaptureProjectile;
            combat.ProjectileContact-=ProjectileContact; combat.ProjectileEnded-=ProjectileEnded;
            if (panelView != null) Destroy(panelView.gameObject);
            ready=false;
        }
        private void OnDestroy() => Release();
    }
}
