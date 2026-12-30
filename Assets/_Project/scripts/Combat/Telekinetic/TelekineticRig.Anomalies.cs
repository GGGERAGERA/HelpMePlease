using System.Collections.Generic;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        private LocalAnomalyZone zone;
        private readonly Dictionary<int, LocalAnomalyZone> itemZones = new();
        private void UpdateItemZones()
        {
            var controller = LevelAnomalyController.Instance;
            foreach (var item in Build.Items)
            {
                if (!item.IsWeapon && !item.IsModule) continue;
                itemZones.TryGetValue(item.Id, out var previous);
                // The view root is the centroid of the whole footprint. Art recoils independently.
                var next = controller != null && controller.isActiveAndEnabled
                    ? controller.FindOrbitZone(views[item.Id].transform.position, previous) : null;
                if (next != null) itemZones[item.Id] = next;
                else itemZones.Remove(item.Id);
            }
        }

        private float FieldRate(TelekineticItem weapon)
        {
            if (weapon.Kind == TelekineticPart.Saw) return 1f;
            if (itemZones.TryGetValue(weapon.Id, out var field) && field is BerserkZone fury && fury != null)
                return fury.FireRateMultiplier;
            return views.TryGetValue(weapon.Id, out var view) && view != null
                ? AnomalyCarrier.FireRate(view.transform.position) : 1f;
        }

        // Interference changes only the shot at emission, based on the barrel's
        // physical footprint centre. The shared combat clock stops during pauses.
        private const float InterferenceDegrees = 18f, InterferenceFrequency = 2.1f;
        private float InterferenceDeflection(TelekineticItem weapon) =>
            weapon.IsWeapon && weapon.Kind != TelekineticPart.Saw &&
            itemZones.TryGetValue(weapon.Id, out var field) && field is GravityZone interference &&
            interference != null && !interference.IsSpecialOrbitMode
                ? InterferenceDegrees * Mathf.Sin(CombatSeconds * InterferenceFrequency) : 0f;

        private const float GlitchPeriod = 8, WarningAt = GlitchPeriod - 1, GlitchDuration = 3;
        private const float GlitchBoost = 1.5f;
        private float anomalyElapsed, glitchClock;
        private readonly System.Random glitchRandom = new();
        private readonly List<GlitchPair> pairs = new();

        private sealed class GlitchPair
        {
            public GlitchZone Field;
            public TelekineticItem Boost, Block;
        }

        public LocalAnomalyType? ActiveAnomaly => zone != null ? zone.AnomalyType : null;
        public bool Suppressed => ActiveAnomaly == LocalAnomalyType.ExplosiveZone;
        public bool GlitchWarning => pairs.Count != 0 && glitchClock >= WarningAt;

        private void TickAnomaly(float dt)
        {
            var controller = LevelAnomalyController.Instance;
            controller?.UseSegmentedOrbitAnomalies();
            var next = controller != null && controller.isActiveAndEnabled
                ? controller.FindOrbitZone(station.Owner.Transform.position, zone) : null;
            if (!ReferenceEquals(zone, next))
            {
                zone = next;
                anomalyElapsed = 0;
                if (Suppressed) ClearEffectState();
            }
            anomalyElapsed += dt;
        }

        // All fields follow the sector's combat clock. Entering a field or opening
        // the constructor never rolls another pair within the same pulse.
        private void TickGlitch(float dt)
        {
            float end = glitchClock + dt;
            ValidatePairs(end >= GlitchPeriod);
            if (glitchClock < GlitchDuration && end >= GlitchDuration) pairs.Clear();
            if (glitchClock < WarningAt && end >= WarningAt) ChoosePairs();
            if (end >= GlitchPeriod)
            {
                end %= GlitchPeriod;
                foreach (var pair in pairs) pair.Field.ShowModulePulse();
                if (end >= GlitchDuration) pairs.Clear();
                if (end >= WarningAt) ChoosePairs();
            }
            glitchClock = end;
        }

        private bool InField(TelekineticItem item, GlitchZone field) => item != null && field != null &&
            itemZones.TryGetValue(item.Id, out var current) && current == field && Build.IsInstalled(item);

        private void ValidatePairs(bool recheck)
        {
            for (int i = pairs.Count - 1; i >= 0; i--)
            {
                var pair = pairs[i];
                if (!InField(pair.Boost, pair.Field)) pair.Boost = null;
                if (!InField(pair.Block, pair.Field)) pair.Block = null;
                if (GlitchWarning)
                {
                    if (pair.Boost == null || pair.Block == null ||
                        (recheck && (!Useful(pair.Boost, true) || !Useful(pair.Block, false)))) pairs.RemoveAt(i);
                }
                else if (pair.Boost == null && pair.Block == null) pairs.RemoveAt(i);
            }
        }

        private void ChoosePairs()
        {
            pairs.Clear();
            foreach (var item in Build.Items)
            {
                if (!item.IsModule || !itemZones.TryGetValue(item.Id, out var zone) || zone is not GlitchZone field) continue;
                bool handled = false;
                foreach (var pair in pairs) if (pair.Field == field) { handled = true; break; }
                if (handled) continue;
                var boost = PickModule(field, null);
                if (boost == null) continue;
                var block = PickModule(field, boost);
                if (block != null) pairs.Add(new GlitchPair { Field = field, Boost = boost, Block = block });
            }
        }

        private TelekineticItem PickModule(GlitchZone field, TelekineticItem exclude)
        {
            int count = 0;
            TelekineticItem result = null;
            foreach (var module in Build.Items)
            {
                if (!module.IsModule || module == exclude || !InField(module, field) || !Useful(module, exclude == null)) continue;
                if (glitchRandom.Next(++count) == 0) result = module;
            }
            return result;
        }

        private bool Useful(TelekineticItem module, bool boost)
        {
            var kind = module.Kind;
            if (kind is TelekineticPart.Crit or TelekineticPart.Double or TelekineticPart.Shred) return false;
            if (kind is not (TelekineticPart.Knock or TelekineticPart.Slow)) return LinkedWeapons(module) > 0;
            // A capped stat must actually change on at least one recipient.
            foreach (var gun in Build.Items)
            {
                if (!gun.IsWeapon || !TelekineticBuild.Adjacent(gun, module)) continue;
                if (kind == TelekineticPart.Knock && Settings(gun).Knockback >= MaxKnockback) continue;
                var total = new WeaponModifiers();
                foreach (var other in Build.Items)
                    if (other.Kind == kind && (boost || other != module) && TelekineticBuild.Adjacent(gun, other))
                        ApplyModule(ref total, other, Build);
                if (kind == TelekineticPart.Knock ? total.Knockback < MaxKnockback : total.SlowReduction < 1 - MinSlowFactor)
                    return true;
            }
            return false;
        }

        private float ModuleFactor(TelekineticItem module)
        {
            if (GlitchWarning) return 1;
            foreach (var pair in pairs)
            {
                if (pair.Boost?.Id == module.Id) return GlitchBoost;
                if (pair.Block?.Id == module.Id) return 0;
            }
            return 1;
        }

        public void ResetAnomaly()
        {
            pairs.Clear();
            itemZones.Clear();
            zone = null;
            anomalyElapsed = glitchClock = 0;
        }
    }
}
