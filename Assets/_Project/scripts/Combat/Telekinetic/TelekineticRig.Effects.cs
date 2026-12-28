using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        internal const int ChainMaxJumps = 3;
        private const float MaxKnockback = 5f, MinSlowFactor = .1f;
        private const float ChainTravelSeconds = .15f;
        private const float ChainFadeSeconds = .14f;
        private const float ChainArcHeight = 1.1f;
        private static readonly Color ChainTail = new(.62f, .49f, 1f, .96f);
        private static readonly Color ChainHead = new(.82f, .99f, 1f);

        private sealed class ImpactCharge
        {
            internal float SplashDamage,ChainDamage,SplashRadius,ChainRadius,Slow=1,SlowSeconds;
            internal bool SplashSpent, ChainSpent, IsRepeat;
            internal TelekineticItem Source;
            internal List<(TelekineticItem Module, float Fraction)> Links;
            // Shotgun pellets share first-hit effects. ECHO gets a fresh volley.
            internal HashSet<EnemyHealth> HitTargets;
            internal ImpactCharge Copy(float damageFraction = 1f, bool repeat = false) => new()
            {
                SplashDamage = SplashDamage * damageFraction, ChainDamage = ChainDamage * damageFraction,
                SplashRadius = SplashRadius, ChainRadius = ChainRadius, Slow = Slow, SlowSeconds = SlowSeconds,
                Source = Source, Links = Links, IsRepeat = IsRepeat || repeat
            };
            internal bool HasImpact => SplashDamage > 0 || ChainDamage > 0 || Slow < 1 || Links != null;
        }
        private sealed class CapturedAttack
        {
            internal TelekineticItem Item;
            internal OrbitalWeaponSettings Profile;
            internal float Damage, AttacksPerSecond, ShotDeflectionDegrees;
            internal Vector2 KnockOrigin;
            internal int Ricochets, Volleys, Quality;
            internal List<float> EchoFractions;
            internal int Echoes => EchoFractions?.Count ?? 0;
            internal ImpactCharge Impact;

            internal CapturedAttack Repeat(float fraction) => new()
            {
                Item = Item, Profile = Profile, Quality = Quality, Damage = Damage * fraction, AttacksPerSecond = AttacksPerSecond,
                Ricochets = Ricochets, Volleys = 1, KnockOrigin = KnockOrigin,
                ShotDeflectionDegrees = ShotDeflectionDegrees, Impact = Impact.Copy(fraction, repeat: true)
            };
        }
        private sealed class DelayedEcho
        {
            internal CapturedAttack Attack;
            internal Vector2 Point, Direction;
            internal float Due;
        }
        private sealed class SlowState
        {
            internal EnemyAnomalyEffects Effects;
            // Each hit lasts the same two combat seconds. A new stronger hit supersedes
            // weaker ones; a later weaker hit must wait for the stronger one to expire.
            internal readonly List<(float Factor, float Until)> Hits = new();
            internal float Multiplier => Hits[0].Factor;
        }
        private readonly Dictionary<long,ImpactCharge> projectileCharges=new();
        private readonly Dictionary<EnemyHealth,SlowState> slowed=new();
        private readonly List<EnemyHealth> expiredSlows=new();
        private readonly List<DelayedEcho> echoes=new();
        private readonly List<GameObject> effectVisuals=new();
        private ImpactCharge emittingImpact;
        public int SplashBursts { get; private set; }
        public int ChainJumps { get; private set; }
        public int EchoShots { get; private set; }
        public int ActiveSlows => slowed.Count;
        public float SlowFactor(EnemyHealth target) => slowed.TryGetValue(target,out var state)?state.Multiplier:1;
        public float CriticalFactor(TelekineticItem item) => ActiveModifiers(item).CritMultiplier;
        internal bool UsesQuality(TelekineticItem item) => DirectedWeaponMerge && item?.SupportsQuality == true;
        internal bool UsesWeaponQuality(TelekineticItem item) => DirectedWeaponMerge &&
            item.Kind is TelekineticPart.Pistol or TelekineticPart.Shotgun or TelekineticPart.Sniper;
        private float WeaponQualityDamage(TelekineticItem item) => UsesWeaponQuality(item)
            ? item.Level switch { 2 => 1.8f, >= 3 => 3.24f, _ => 1f }
            : 1 + .25f * (item.Level - 1);
        private float WeaponQualityRange(TelekineticItem item) => UsesWeaponQuality(item)
            ? item.Level switch { 2 => 1.15f, >= 3 => 1.32f, _ => 1f } : 1f;

        // At most two upgraded appearances per ranged weapon. Replace a snapshot
        // on live tuning so that shots already in flight keep their original art.
        private readonly Dictionary<(TelekineticPart, int), OrbitalWeaponSettings.ProjectileStyle> qualityStyles = new();

        private OrbitalWeaponSettings.ProjectileStyle QualityPresentation(TelekineticItem item, OrbitalWeaponSettings.ProjectileStyle style)
        {
            if (style == null || !UsesWeaponQuality(item) || item.Level < 2) return style;
            int grade = Mathf.Min(item.Level, 3);
            bool final = grade == 3;
            float visibleScale = final ? 1.55f : 1.24f;
            Vector2 originalVisual = style.VisualBodySize.x > 0 && style.VisualBodySize.y > 0 ? style.VisualBodySize : style.BodySize;
            Vector2 visual = originalVisual * visibleScale;
            float seconds = style.TrailSeconds * (final ? 1.25f : 1.12f);
            float width = style.TrailWidth * (final ? 1.4f : 1.2f);
            float opacity = Mathf.Clamp01(style.TrailOpacity * (final ? 1.2f : 1.1f));
            var key = (item.Kind, grade);
            if (qualityStyles.TryGetValue(key, out var cached) &&
                cached.BodySize.Equals(style.BodySize) && ReferenceEquals(cached.BodySprite, style.BodySprite) &&
                cached.VisualBodySize.Equals(visual) && cached.TrailSeconds == seconds &&
                cached.TrailWidth == width && cached.TrailOpacity == opacity)
                return cached;

            return qualityStyles[key] = new OrbitalWeaponSettings.ProjectileStyle
            {
                Color = WeaponQualityArt.Energy(grade),
                BodySize = style.BodySize, BodySprite = style.BodySprite,
                VisualBodySize = visual, UseAuthoredBodyColor = true,
                VisualQuality = grade, ParticleVisualScale = visibleScale,
                UseAuthoredTrailColors = false, TrailSeconds = seconds,
                TrailWidth = width, TrailOpacity = opacity
            };
        }

        public float BaseDamage(TelekineticItem item) => Settings(item).Damage*station.GetModuleMetaDamageMultiplier(Settings(item).Kind)*
            (item.Kind==TelekineticPart.Saw ? station.State.ContactDamageMultiplier : station.State.ShootingDamageMultiplier)*WeaponQualityDamage(item);
        public static bool Affects(TelekineticPart module,TelekineticItem weapon) => weapon.IsWeapon &&
            (weapon.Kind!=TelekineticPart.Saw || module!=TelekineticPart.RIC && module!=TelekineticPart.Pierce);

        private void BindEffectCallbacks()
        {
            EnemyHealth.Despawned += ForgetTarget;
            combat.ProjectileSpawned+=CaptureProjectile;
            combat.ProjectileContact+=ProjectileContact;
            combat.ProjectileEnded+=ProjectileEnded;
        }
        private void CaptureProjectile(long id,int weapon,Vector2 direction)
        { if (emittingImpact!=null && emittingImpact.HasImpact) projectileCharges.Add(id,emittingImpact); }
        private void ProjectileEnded(long id,bool cancelled) => projectileCharges.Remove(id);
        private void ProjectileContact(long id, EnemyHealth target, float damage, bool killed, bool shield)
        {
            if (shield || damage <= 0 || !projectileCharges.TryGetValue(id, out var charge)) return;
            ApplyImpact(charge, target, target.transform.position, killed, damage);
        }
        private CapturedAttack CaptureAttack(TelekineticItem item) => DescribeAttack(item, ActiveModifiers(item));

        private CapturedAttack DescribeAttack(TelekineticItem item, WeaponModifiers modifiers)
        {
            var s=Settings(item);
            // Copy only this attack. Shared authored settings and live projectiles are never changed.
            var profile=new OrbitalWeaponSettings
            {
                Kind=s.Kind,Category=s.Category,WeaponVisual=s.WeaponVisual,ProjectileVisual=s.ProjectileVisual,
                Presentation=QualityPresentation(item, s.Presentation),SweptBodySizeOverride=s.SweptBodySizeOverride,ShotSound=s.ShotSound,ProjectileVisualScale=s.ProjectileVisualScale,ProjectileTrailSeconds=s.ProjectileTrailSeconds,
                Damage=s.Damage,FireInterval=s.FireInterval,Range=s.Range*WeaponQualityRange(item),ProjectileSpeed=s.ProjectileSpeed,ProjectileRadius=s.ProjectileRadius,
                BurstShots=s.BurstShots,BurstInterval=s.BurstInterval,Pellets=s.Pellets,SpreadDegrees=s.SpreadDegrees,
                BodyPierces=s.BodyPierces+Mathf.RoundToInt(Modules.PierceBodies*modifiers.PierceStrength),
                BypassShields=s.BypassShields || modifiers.BypassShields,
                Knockback=Mathf.Lerp(s.Knockback, MaxKnockback, modifiers.Knockback / MaxKnockback),Color=s.Color,
                ContactRadius=s.ContactRadius*station.State.ContactSizeMultiplier,
                ContactHitInterval=s.ContactHitInterval,SpinDegreesPerSecond=s.SpinDegreesPerSecond
            };
            float damage = BaseDamage(item) * modifiers.DamageMultiplier * modifiers.CritMultiplier;
            return new CapturedAttack
            {
                Quality = UsesWeaponQuality(item) ? item.Level : 1,
                Item=item,Profile=profile,Damage=damage,AttacksPerSecond=modifiers.RateMultiplier*FieldRate(item)/BaseAttackInterval(item),
                Ricochets=modifiers.Ricochets,Volleys=1+modifiers.ExtraAttacks,EchoFractions=modifiers.EchoFractions,
                Impact=new ImpactCharge { Source=item, Links=modifiers.Links, SplashDamage=damage*modifiers.SplashFraction,
                    ChainDamage=damage*modifiers.ChainFraction,
                    SplashRadius=Modules.SplashRadius,ChainRadius=Modules.ChainRadius,
                    Slow=Mathf.Max(MinSlowFactor,1-modifiers.SlowReduction),SlowSeconds=Modules.SlowSeconds }
            };
        }

        private struct DiskContact
        {
            public EnemyDirectionalShield Shield;
            public Vector2? Plate;
            public Collider2D Body;
            public Vector2 BodyEntry;
        }
        private (Vector2 Origin, float Angle)? previousDiskPose;
        private readonly List<(int Blade, EnemyHealth Target, float Until)> diskCooldowns = new();
        private readonly List<RaycastHit2D> diskSweep = new();
        private readonly List<Collider2D> diskOverlaps = new();
        private readonly Dictionary<EnemyHealth, DiskContact> diskContacts = new();

        private bool SweepDisk(TelekineticItem blade, Vector2 center)
        {
            float radius = DiskRadius;
            diskContacts.Clear();
            if (previousDiskPose is { } previous)
            {
                // Approximate turns in small arcs. A long chord would cut through the protected
                // gap near the player and miss enemies at the tip of an extended arm.
                Vector2 origin = Construction.position;
                Vector2 arm = center - origin;
                float turn = Mathf.DeltaAngle(previous.Angle, Angle);
                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(turn) / 10f));
                Vector2 from = previous.Origin + (Vector2)(Quaternion.Euler(0, 0, -turn) * arm);
                for (int step = 1; step <= steps; step++)
                {
                    float t = (float)step / steps;
                    Vector2 to = step == steps ? center : Vector2.Lerp(previous.Origin, origin, t)
                        + (Vector2)(Quaternion.Euler(0, 0, turn * (t - 1f)) * arm);
                    if (to == from) continue;
                    Vector2 delta = to - from;
                    Physics2D.CircleCast(from, radius, delta.normalized, ContactFilter2D.noFilter, diskSweep, delta.magnitude);
                    foreach (var hit in diskSweep) CollectContact(hit.collider, hit.centroid);
                    from = to;
                }
            }
            OverlapDisk(center, radius);
            foreach (var hit in diskCooldowns)
                if (hit.Blade == blade.Id) diskContacts.Remove(hit.Target);
            return diskContacts.Count > 0;
        }

        private void OverlapDisk(Vector2 center, float radius)
        {
            Physics2D.OverlapCircle(center, radius, ContactFilter2D.noFilter, diskOverlaps);
            foreach (var hit in diskOverlaps) CollectContact(hit, center);
        }

        private void CollectContact(Collider2D collider, Vector2 center)
        {
            var enemy = collider.GetComponentInParent<EnemyHealth>();
            if (enemy == null || enemy.IsDead || !enemy.isActiveAndEnabled || enemy.gameObject.scene != gameObject.scene) return;
            if (!diskContacts.TryGetValue(enemy, out var contact))
                enemy.TryGetComponent(out contact.Shield);
            if (contact.Shield != null && collider == contact.Shield.ShieldCollider)
            {
                // A plate reached *after* entering from behind must not intercept that hit.
                if (contact.Body != null || !contact.Shield.Covers(center - contact.Shield.Center)) return;
                contact.Plate ??= center;
            }
            else if (contact.Body == null)
            {
                contact.Body = collider;
                contact.BodyEntry = center;
            }
            diskContacts[enemy] = contact;
        }

        private bool StrikeDisk(CapturedAttack attack, int volleys, ref Vector2 point, bool swept)
        {
            var profile = attack.Profile;
            if (!swept)
            {
                // ECHO repeats only the captured disk, never a new swing from the live mount.
                diskContacts.Clear();
                OverlapDisk(point, profile.ContactRadius);
            }
            bool struck = false, damaged = false;
            var impact = attack.Impact.Copy();
            foreach (var (target, contact) in diskContacts)
            {
                if (target == null || target.IsDead) continue;
                Vector2 entry = contact.Plate ?? contact.BodyEntry;
                bool blocked = !profile.BypassShields && contact.Shield != null &&
                    contact.Shield.BlockDiskContact(entry, profile.ContactRadius + .001f);
                if (!blocked && contact.Body == null) continue;
                // One echo per attack, located where the blade actually made contact.
                if (!struck) point = blocked ? entry : contact.BodyEntry;
                struck = true;
                if (swept) diskCooldowns.Add((attack.Item.Id, target, CombatSeconds + 1f / attack.AttacksPerSecond));
                if (blocked) continue;

                var center = contact.BodyEntry;
                Vector2 normal = ((Vector2)contact.Body.bounds.center - center).normalized;
                float before = target.CurrentHealth;
                for (int shot = 0; shot < volleys && !target.IsDead; shot++)
                    combat.ApplyBodyDamage(target, attack.Damage, center);
                if (target.CurrentHealth >= before) continue;
                damaged = true;
                FlashBladeEdge(center, normal, profile);
                ApplyImpact(impact, target, target.transform.position, target.IsDead, attack.Damage);
                if (profile.Knockback > 0 && !target.IsDead && target.TryGetComponent<EnemyMovement>(out var movement))
                    movement.ApplyKnockback(((Vector2)contact.Body.bounds.center - attack.KnockOrigin).normalized, profile.Knockback);
            }
            if (damaged && CombatSeconds >= nextContactAudio)
            {
                if (AudioService.Instance != null) AudioService.Instance.PlayAt(profile.ShotSound, point);
                else audioSource.PlayOneShot(SawClip, .16f);
                nextContactAudio = CombatSeconds + .08f;
            }
            return struck;
        }

        private bool EmitCaptured(CapturedAttack attack,int volleys,ref Vector2 point,Vector2 direction,bool contactsReady=false)
        {
            var item=attack.Item; var profile=attack.Profile;
            if (item.Kind == TelekineticPart.Saw) return StrikeDisk(attack, volleys, ref point, contactsReady);
            for (int shot=0;shot<volleys;shot++)
            {
                var volley=new Subject42.Combat.OrbitalStation.ProductionOrbitalCombatAdapter.ProjectileVolley(++volleyId);
                emittingImpact=attack.Impact.HasImpact?attack.Impact.Copy():null;
                for (int i=0;i<profile.Pellets;i++)
                {
                    float angle=profile.Pellets>1 ? Mathf.Lerp(-.5f,.5f,(float)i/(profile.Pellets-1))*profile.SpreadDegrees : 0;
                    Vector2 flight=Quaternion.Euler(0,0,angle + attack.ShotDeflectionDegrees)*direction;
                    Vector2 origin=point+direction*.3f+new Vector2(-direction.y,direction.x)*shot*.09f;
                    combat.SpawnRigDirectionalProjectile(origin,flight,profile,volley,attack.Damage,item.Id,attack.Ricochets);
                }
                emittingImpact=null;
            }
            // Play once per attack, including ECHO at its recorded world point.
            // The older standalone constructor lab has no scene audio service.
            if (AudioService.Instance != null)
                AudioService.Instance.PlayWeaponShot(profile.ShotSound, point, attack.Quality);
            else if (ShotClip != null) audioSource.PlayOneShot(ShotClip, .08f);
            return true;
        }
        private void ApplyImpact(ImpactCharge charge, EnemyHealth target, Vector2 point, bool killed, float damage)
        {
            if (Suppressed) return;
            if (!killed && (charge.Slow < 1 || charge.Links != null) && (charge.HitTargets ??= new()).Add(target))
            {
                if (charge.Links != null) ResolveLinks(charge, target, damage);
                if (charge.Slow < 1 && !target.IsDead) ApplySlow(target, charge.Slow, charge.SlowSeconds);
            }
            if (charge.SplashDamage>0 && !charge.SplashSpent)
            {
                charge.SplashSpent = true;
                SplashBursts++; RingEffect(point,charge.SplashRadius,PartColor(TelekineticPart.Splash));
                foreach (var other in combat.FindNearestMany(point,charge.SplashRadius,int.MaxValue))
                    if (other!=target && other.gameObject.scene==gameObject.scene) combat.ApplyDamage(other,charge.SplashDamage,point);
            }
            // All pellets and later contacts from this volley share the same charge.
            if (killed && charge.ChainDamage>0 && !charge.ChainSpent)
            {
                charge.ChainSpent = true;
                StartCoroutine(ApplyChain(charge, target.transform.position));
            }
        }

        private readonly struct LinkMark
        {
            public readonly TelekineticItem Module, First;
            public readonly EnemyHealth Target;
            public readonly float Bonus, Until;
            public LinkMark(TelekineticItem module, TelekineticItem first, EnemyHealth target, float bonus, float until)
            {
                Module = module;
                First = first;
                Target = target;
                Bonus = bonus;
                Until = until;
            }
        }
        private readonly List<LinkMark> linkMarks = new();
        public int ActiveLinkMarks => linkMarks.Count;

        // Membership is captured on firing and checked again on contact. A projectile in flight
        // cannot acquire a new LINK through a later placement or use a disconnected one.
        private bool StillLinked(TelekineticItem module, TelekineticItem weapon) =>
            Build.IsInstalled(module) && Build.IsInstalled(weapon) &&
            TelekineticBuild.Adjacent(module, weapon) && LinkedWeapons(module) >= 2;

        private void PruneDisconnectedLinks()
        {
            for (int i = linkMarks.Count - 1; i >= 0; i--)
            {
                var mark = linkMarks[i];
                if (!StillLinked(mark.Module, mark.First)) linkMarks.RemoveAt(i);
            }
        }

        private void ResolveLinks(ImpactCharge charge, EnemyHealth target, float directDamage)
        {
            float bonus = 0;
            foreach (var (module, fraction) in charge.Links)
            {
                if (!StillLinked(module, charge.Source)) continue;
                bool found = false;
                for (int i = linkMarks.Count - 1; i >= 0; i--)
                {
                    var mark = linkMarks[i];
                    if (mark.Target != target || mark.Module != module) continue;
                    found = true;
                    if (mark.First != charge.Source)
                    {
                        bonus = Mathf.Max(bonus, mark.Bonus);
                        linkMarks.RemoveAt(i);
                    }
                    break;
                }
                if (!found && !charge.IsRepeat)
                    linkMarks.Add(new LinkMark(module, charge.Source, target, directDamage * fraction,
                        CombatSeconds + TelekineticModuleTuning.LinkSeconds));
            }
            if (bonus <= 0) return;

            // The triggering hit has already passed the shield. The bonus has no projectile,
            // no secondary charge and cannot count as a direct CHAIN kill.
            Vector2 point = (Vector2)target.transform.position + Vector2.up * .7f;
            combat.ApplyBodyDamage(target, bonus, point);
            var tint = PartColor(TelekineticPart.Link);
            station.FlashLink(point - Vector2.right * .48f, point + Vector2.right * .48f, tint, .18f, widthScale: 2);
            station.FlashLink(point - Vector2.up * .28f, point + Vector2.up * .28f, Color.white, .12f);
        }

        private void ForgetTarget(EnemyHealth target)
        {
            for (int i = linkMarks.Count - 1; i >= 0; i--)
                if (linkMarks[i].Target == target) linkMarks.RemoveAt(i);
            for (int i = diskCooldowns.Count - 1; i >= 0; i--)
                if (diskCooldowns[i].Target == target) diskCooldowns.RemoveAt(i);
            ClearSlow(target);
        }

        private void ClearSlow(EnemyHealth target)
        {
            if (slowed.Remove(target, out var state) && state.Effects != null) state.Effects.ExitZone(this);
        }

        private IEnumerator ApplyChain(ImpactCharge charge, Vector2 point)
        {
            var scene = gameObject.scene;
            var next = combat.FindNearest(point, charge.ChainRadius, scene);
            if (next == null) yield break;

            var line = EffectLine(ChainTail, .11f, worldSorted: true);
            line.endColor = ChainHead;
            var points = new Vector3[7];
            line.positionCount = points.Length;
            Vector2 endpoint = point;
            for (int hop = 0; hop < ChainMaxJumps; hop++)
            {
                float startedAt = Time.time;
                bool retargeted = false;
                while (true)
                {
                    if (!ChainArcActive(line)) yield break;
                    if (next == null || !next.isActiveAndEnabled || next.IsDead)
                    {
                        next = retargeted ? null : combat.FindNearest(point, charge.ChainRadius, scene);
                        if (next == null)
                        {
                            Destroy(line.gameObject);
                            yield break;
                        }
                        retargeted = true;
                    }

                    endpoint = next.transform.position;
                    float progress = Mathf.Clamp01((Time.time - startedAt) / ChainTravelSeconds);
                    line.widthMultiplier = Mathf.Lerp(.11f, .17f, progress * progress);
                    DrawChainArc(line, points, point, endpoint, 0f,
                        Mathf.Lerp(.32f, 1f, progress), progress < .55f ? 1f : -1f);
                    if (progress >= 1f) break;
                    yield return null;
                }

                if (!combat.ApplyDamage(next, charge.ChainDamage, point)) break;
                ChainJumps++;
                if (!next.IsDead || hop + 1 == ChainMaxJumps) break;

                var following = combat.FindNearest(endpoint, charge.ChainRadius, scene);
                if (following == null) break;
                point = endpoint;
                next = following;
                yield return null;
            }

            float fadeAt = Time.time;
            for (float age = 0; age < ChainFadeSeconds; age = Time.time - fadeAt)
            {
                if (!ChainArcActive(line)) yield break;
                if (next != null && next.isActiveAndEnabled && !next.IsDead) endpoint = next.transform.position;
                float progress = age / ChainFadeSeconds;
                line.startColor = new Color(ChainTail.r, ChainTail.g, ChainTail.b, ChainTail.a * (1f - progress));
                line.endColor = new Color(ChainHead.r, ChainHead.g, ChainHead.b, 1f - progress);
                line.widthMultiplier = Mathf.Lerp(.17f, .03f, progress);
                DrawChainArc(line, points, point, endpoint, Mathf.SmoothStep(0f, 1f, progress), 1f, -1f);
                yield return null;
            }
            if (line != null) Destroy(line.gameObject);
        }

        private bool ChainArcActive(LineRenderer line) => line != null && line.gameObject.activeSelf && !Suppressed;
        private void ApplySlow(EnemyHealth target, float multiplier, float seconds)
        {
            if (!target.TryGetComponent<EnemyMovement>(out _)) return;
            if (!slowed.TryGetValue(target, out var state))
            {
                state = new SlowState { Effects = EnemyAnomalyEffects.GetOrCreate(target) };
                slowed.Add(target, state);
            }
            var hits = state.Hits;
            while (hits.Count > 0 && hits[^1].Factor >= multiplier) hits.RemoveAt(hits.Count - 1);
            hits.Add((multiplier, CombatSeconds + seconds));
            if (hits.Count == 1) SetSlowSpeed(state);
        }

        private void SetSlowSpeed(SlowState state) =>
            state.Effects.EnterZone(this, state.Multiplier, new Color(.65f, .85f, 1));
        private void TickEffectTimers()
        {
            for (int i = linkMarks.Count - 1; i >= 0; i--)
            {
                var mark = linkMarks[i];
                if (mark.Until <= CombatSeconds || mark.Target == null || mark.Target.IsDead) linkMarks.RemoveAt(i);
            }
            for (int i=echoes.Count-1;i>=0;i--)
            {
                var echo=echoes[i]; if (echo.Due>CombatSeconds) continue;
                echoes.RemoveAt(i);
                if (EmitCaptured(echo.Attack,1,ref echo.Point,echo.Direction)) { EchoShots++; echo.Attack.Item.Shots++; ShotsFired++; }
            }
            expiredSlows.Clear();
            foreach (var pair in slowed)
            {
                var hits = pair.Value.Hits;
                if (pair.Key != null && !pair.Key.IsDead)
                {
                    if (hits[0].Until > CombatSeconds) continue;
                    do { hits.RemoveAt(0); } while (hits.Count > 0 && hits[0].Until <= CombatSeconds);
                    if (hits.Count > 0)
                    {
                        SetSlowSpeed(pair.Value);
                        continue;
                    }
                }
                expiredSlows.Add(pair.Key);
            }
            foreach (var target in expiredSlows) ClearSlow(target);
            effectVisuals.RemoveAll(go=>go==null);
        }
        private LineRenderer EffectLine(Color color, float width = .035f, bool worldSorted = false)
        {
            var go = new GameObject("Telekinetic effect pulse");
            // A chain crosses different actors, so it must sort outside the player's group.
            if (!worldSorted) go.transform.SetParent(transform, false);
            else if (go.scene != gameObject.scene) SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            effectVisuals.Add(go);
            var line=go.AddComponent<LineRenderer>(); line.sharedMaterial=SpriteMaterial; line.startColor=line.endColor=color;
            line.widthMultiplier=width; line.sortingLayerName="Player"; line.sortingOrder=65;
            return line;
        }

        private static void DrawChainArc(LineRenderer line, Vector3[] points, Vector2 from, Vector2 to,
            float tail, float head, float polarity)
        {
            from.y += ChainArcHeight;
            to.y += ChainArcHeight;
            Vector2 delta = to - from;
            Vector2 kink = Vector2.Perpendicular(delta.normalized) * Mathf.Clamp(delta.magnitude * .18f, .1f, .23f);
            for (int i = 0; i < points.Length; i++)
            {
                float t = Mathf.Lerp(tail, head, (float)i / (points.Length - 1));
                float crown = 4f * t * (1f - t);
                float zigzag = i == 0 || i == points.Length - 1 ? 0f : (i % 2 == 0 ? polarity : -polarity);
                points[i] = from + delta * t + (Vector2.up * .22f + kink * zigzag) * crown;
            }
            line.SetPositions(points);
        }
        private void RingEffect(Vector2 point,float radius,Color color)
        {
            var line=EffectLine(color); line.positionCount=17;
            for (int i=0;i<=16;i++) { float a=i*Mathf.PI/8; line.SetPosition(i,point+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius); }
            Destroy(line.gameObject,.18f);
        }
        private void ClearEffectState()
        {
            echoes.Clear(); linkMarks.Clear(); projectileCharges.Clear(); emittingImpact=null;
            foreach (var state in slowed.Values)
                if (state.Effects != null) state.Effects.ExitZone(this);
            slowed.Clear();
            foreach (var visual in effectVisuals) if (visual!=null) { visual.SetActive(false); Destroy(visual); }
            effectVisuals.Clear(); SplashBursts=ChainJumps=EchoShots=0;
        }
    }
}
