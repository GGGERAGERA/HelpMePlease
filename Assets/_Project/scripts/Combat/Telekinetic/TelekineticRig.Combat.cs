using System.Collections.Generic;
using System.Linq;
using Subject42.Combat.OrbitalStation;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        private long volleyId;
        // The layout is immutable between constructor edits in a directed run.
        // Cache topology, never dynamic field/Glitch effects or the actual multipliers.
        private TelekineticBuild cachedConnectionsLayout;
        private readonly Dictionary<TelekineticItem, TelekineticItem[]> cachedWeaponLinks = new();
        private readonly Dictionary<TelekineticItem, TelekineticItem[]> cachedRateLinks = new();
        private readonly Dictionary<TelekineticItem, TelekineticItem[]> cachedEnergyLinks = new();

        private void RebuildConnections()
        {
            cachedWeaponLinks.Clear();
            cachedRateLinks.Clear();
            cachedEnergyLinks.Clear();
            cachedConnectionsLayout = Build.HasPermanentField ? Build : null;
            if (cachedConnectionsLayout == null) return;
            foreach (var item in Build.Items)
            {
                if (item.IsWeapon)
                {
                    cachedWeaponLinks[item] = LinkedModules(item, Build).ToArray();
                    cachedRateLinks[item] = Build.Neighbours(item).Where(part => part.Kind == TelekineticPart.FR).ToArray();
                }
                else if (EnergyAffects(item))
                    cachedEnergyLinks[item] = Build.Neighbours(item).Where(part => part.Kind == TelekineticPart.Energy).ToArray();
            }
        }
        public OrbitalWeaponSettings Settings(TelekineticItem item) => WeaponProfile(item.Kind);
        internal OrbitalWeaponSettings WeaponProfile(TelekineticPart kind) => kind switch
        {
            TelekineticPart.Pistol => Pistol,
            TelekineticPart.Shotgun => Shotgun,
            TelekineticPart.Sniper => Sniper,
            TelekineticPart.Saw => Saw,
            _ => throw new System.ArgumentOutOfRangeException(nameof(kind))
        };
        public float DamageFactor(TelekineticItem item) => ActiveModifiers(item).DamageMultiplier;
        // A cooldown only needs FR. Don't allocate snapshots for ECHO or LINK each frame.
        public float RateFactor(TelekineticItem item)
        {
            var rate = new WeaponModifiers();
            if (!Suppressed)
            {
                if (cachedConnectionsLayout == Build && cachedRateLinks.TryGetValue(item, out var linked))
                {
                    foreach (var module in linked) ApplyModule(ref rate, module, Build);
                }
                else if (Build.IsInstalled(item))
                    for (int i = 0; i < Build.Items.Count; i++)
                    {
                        var module = Build.Items[i];
                        if (module.Kind == TelekineticPart.FR && TelekineticBuild.Adjacent(module, item))
                            ApplyModule(ref rate, module, Build);
                    }
            }
            float tempo = UsesDirectedAim && item.Kind != TelekineticPart.Saw ? MovementRateMultiplier : 1f;
            return rate.RateMultiplier * FieldRate(item) * tempo;
        }
        public int ExtraShots(TelekineticItem item) => ActiveModifiers(item).ExtraAttacks;
        public int Ricochets(TelekineticItem item) => ActiveModifiers(item).Ricochets;
        public int LinkedWeapons(TelekineticItem module) => CountWeapons(module, Build);
        private static int CountWeapons(TelekineticItem module, TelekineticBuild layout)
        {
            int count = 0;
            for (int i = 0; i < layout.Items.Count; i++)
            {
                var weapon = layout.Items[i];
                if (FeedsWeapon(module, weapon) && TelekineticBuild.Adjacent(module, weapon)) count++;
            }
            return count;
        }

        private float BaseAttackInterval(TelekineticItem item) => item.Kind == TelekineticPart.Saw
            ? Saw.ContactHitInterval : Settings(item).FireInterval / station.State.ShootingRateMultiplier;

        private static bool FeedsWeapon(TelekineticItem module, TelekineticItem weapon) =>
            module.IsModule && Affects(module.Kind, weapon);

        private static bool EnergyAffects(TelekineticItem module) => module.IsModule &&
            module.Kind is not (TelekineticPart.Double or TelekineticPart.Shred or TelekineticPart.Echo or TelekineticPart.Link);

        private float ModuleEnergyBonus(TelekineticItem module, TelekineticBuild layout)
        {
            if (!EnergyAffects(module)) return 0f;
            if (layout == cachedConnectionsLayout && cachedEnergyLinks.TryGetValue(module, out var linked))
            {
                float bonus = 0f;
                foreach (var item in linked) bonus += Modules.EnergyBonus * item.Level;
                return bonus;
            }
            return layout.IsInstalled(module)
                ? layout.Neighbours(module).Where(item => item.Kind == TelekineticPart.Energy).Sum(item => Modules.EnergyBonus * item.Level)
                : 0f;
        }

        private static IEnumerable<TelekineticItem> LinkedModules(TelekineticItem weapon, TelekineticBuild layout)
        {
            if (!layout.IsInstalled(weapon)) yield break;
            foreach (var module in layout.Neighbours(weapon))
                if (FeedsWeapon(module, weapon) && (module.Kind != TelekineticPart.Link || CountWeapons(module, layout) >= 2))
                    yield return module;
        }

        private struct WeaponModifiers
        {
            public float DamageBonus, RateBonus, CritBonus, PierceStrength, SplashFraction, ChainFraction, SlowReduction, Knockback;
            public int ExtraAttacks, Ricochets;
            public List<float> EchoFractions;
            public List<(TelekineticItem Module, float Fraction)> Links;
            public bool BypassShields;
            public float DamageMultiplier => 1 + DamageBonus;
            public float RateMultiplier => 1 + RateBonus;
            public float CritMultiplier => 1 + CritBonus;
        }

        // The current layout is the source of both weapon stats and constructor information.
        private WeaponModifiers ActiveModifiers(TelekineticItem weapon, TelekineticBuild layout = null)
        {
            layout ??= Build;
            var result = new WeaponModifiers();
            if (!Suppressed)
            {
                if (layout == cachedConnectionsLayout && cachedWeaponLinks.TryGetValue(weapon, out var linked))
                {
                    foreach (var module in linked) ApplyModule(ref result, module, layout);
                }
                else
                    foreach (var module in LinkedModules(weapon, layout))
                        ApplyModule(ref result, module, layout);
            }
            return result;
        }

        private float ModuleStrength(TelekineticItem module)
        {
            if (DirectedWeaponMerge && module.Kind is TelekineticPart.DMG or TelekineticPart.FR)
                return module.Level switch { 2 => 1.8f, 3 => 3.2f, _ => 1f };
            if (module.Kind == TelekineticPart.RIC)
                return DirectedWeaponMerge && module.Level == 3 ? 4 : module.Level;
            return Modules.Strength(module);
        }

        private void ApplyModule(ref WeaponModifiers result, TelekineticItem module, TelekineticBuild layout)
        {
            float factor = ModuleFactor(module);
            if (factor == 0) return;
            float strength = ModuleStrength(module)
                * (1 + ModuleEnergyBonus(module, layout)) * factor;
            AddModuleEffect(ref result, module, strength, factor);
        }

        private void AddModuleEffect(ref WeaponModifiers result, TelekineticItem module, float strength, float factor)
        {
            switch (module.Kind)
            {
                case TelekineticPart.DMG: result.DamageBonus += (Modules.DamageMultiplier - 1) * strength; break;
                case TelekineticPart.FR: result.RateBonus += (Modules.RapidMultiplier - 1) * strength; break;
                case TelekineticPart.Double: result.ExtraAttacks++; break;
                case TelekineticPart.RIC: result.Ricochets += Mathf.RoundToInt(strength); break;
                case TelekineticPart.Pierce: result.PierceStrength += strength; break;
                case TelekineticPart.Splash: result.SplashFraction += Modules.SplashDamageFraction * strength; break;
                case TelekineticPart.Chain: result.ChainFraction += Modules.ChainDamageFraction * strength; break;
                case TelekineticPart.Crit: result.CritBonus += (Modules.CritMultiplier - 1) * strength; break;
                case TelekineticPart.Slow: result.SlowReduction += (1 - Modules.SlowMultiplier) * strength; break;
                case TelekineticPart.Shred: result.BypassShields = true; break;
                case TelekineticPart.Knock: result.Knockback += Modules.KnockBonus * strength; break;
                case TelekineticPart.Echo:
                    (result.EchoFractions ??= new()).Add(TelekineticModuleTuning.EchoFraction(module.Level) * factor);
                    break;
                case TelekineticPart.Link:
                    (result.Links ??= new()).Add((module, TelekineticModuleTuning.LinkFraction(module.Level) * factor));
                    break;
            }
        }

        private void TickWeapons(float dt, bool directed)
        {
            for (int i = diskCooldowns.Count - 1; i >= 0; i--)
            {
                var hit = diskCooldowns[i];
                if (hit.Until <= CombatSeconds || hit.Target == null || hit.Target.IsDead || !hit.Target.isActiveAndEnabled)
                    diskCooldowns.RemoveAt(i);
            }
            foreach (var item in Build.Items)
            {
                if (!item.IsWeapon) continue;
                var view = views[item.Id].transform;
                var art = view.GetChild(0);
                Vector2 point = view.position;
                Vector2 direction = view.right;
                bool saw = item.Kind == TelekineticPart.Saw;
                if (saw)
                {
                    view.localScale = Vector3.one * station.State.ContactSizeMultiplier;
                    art.Rotate(0, 0, Saw.SpinDegreesPerSecond * dt, Space.Self);
                    if (!SweepDisk(item, point)) continue;
                }
                else
                {
                    // Only the artwork recoils. Aim and muzzle coordinates stay on the grid.
                    art.localPosition = Vector3.MoveTowards(art.localPosition, Vector3.zero, dt * 1.5f);
                    if (item.ShotRemaining > 0) item.ShotRemaining -= dt * RateFactor(item);
                    if (item.ShotRemaining > 0) continue;
                }
                var attack = CaptureAttack(item);
                if (directed && !saw) attack.ShotDeflectionDegrees = InterferenceDeflection(item);
                if (saw) attack.KnockOrigin = station.Owner.Transform.position;
                if (!EmitCaptured(attack, attack.Volleys, ref point, direction, saw)) continue;
                if (!saw)
                {
                    TriggerWeaponEffects(item);
                    float recoil = Settings(item).Recoil;
                    if (attack.Quality > 1)
                        recoil = Mathf.Max(recoil, Mathf.Min(.4f, recoil * (attack.Quality == 3 ? 1.35f : 1.1f)));
                    art.localPosition = Vector3.left * recoil;
                    item.ShotRemaining = BaseAttackInterval(item);
                }
                item.Shots+=attack.Volleys; ShotsFired+=attack.Volleys;
                if (attack.EchoFractions != null)
                    foreach (float fraction in attack.EchoFractions)
                        echoes.Add(new DelayedEcho { Attack = attack.Repeat(fraction), Point = point, Direction = direction,
                            Due = CombatSeconds + Modules.EchoDelay });
            }
            previousDiskPose = (Construction.position, Angle);
        }
    }
}
