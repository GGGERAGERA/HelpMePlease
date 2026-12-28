using System;
using System.Collections.Generic;
using System.Linq;
using Subject42.Combat.Telekinetic;

namespace Subject42.Combat.OrbitalStation
{
    public sealed partial class OrbitalRewardProvider
    {
        internal static TelekineticPart? GetRigPart(OrbitalModuleKind kind) => kind switch
        {
            OrbitalModuleKind.Pistol => TelekineticPart.Pistol,
            OrbitalModuleKind.Shotgun => TelekineticPart.Shotgun,
            OrbitalModuleKind.Saw => TelekineticPart.Saw,
            OrbitalModuleKind.Sniper => TelekineticPart.Sniper,
            _ => null
        };

        public static TelekineticPart? GetRigPart(OrbitalRewardKind kind) =>
            GetModuleKind(kind) is OrbitalModuleKind module ? GetRigPart(module) : kind switch
        {
            OrbitalRewardKind.DamageLink=>TelekineticPart.DMG, OrbitalRewardKind.FireRateLink=>TelekineticPart.FR,
            OrbitalRewardKind.ExtraShotLink=>TelekineticPart.Double, OrbitalRewardKind.RicochetLink=>TelekineticPart.RIC,
            OrbitalRewardKind.RigEnergy=>TelekineticPart.Energy,
            OrbitalRewardKind.RigPierce=>TelekineticPart.Pierce, OrbitalRewardKind.RigSplash=>TelekineticPart.Splash,
            OrbitalRewardKind.RigChain=>TelekineticPart.Chain, OrbitalRewardKind.RigCrit=>TelekineticPart.Crit,
            OrbitalRewardKind.RigSlow=>TelekineticPart.Slow, OrbitalRewardKind.RigShred=>TelekineticPart.Shred,
            OrbitalRewardKind.RigKnock=>TelekineticPart.Knock, OrbitalRewardKind.RigEcho=>TelekineticPart.Echo,
            OrbitalRewardKind.RigLink=>TelekineticPart.Link,
            _=>null
        };

        // Check the owned size at presentation time. Skipping and a casino start
        // both keep the next step eligible without a second progression counter.
        private static bool CanOfferExpansion(TelekineticBuild build, int sector) =>
            !build.HasPermanentField && (build.AvailableRadius switch { 2 => sector >= 3, 3 => sector >= 5, _ => false });

        internal static bool IsUsefulRigReward(OrbitalRewardKind kind, TelekineticBuild build)
        {
            // Earned parts and explicit test grants remain valid even when not offered.
            if (kind is OrbitalRewardKind.RigCrit or OrbitalRewardKind.ExtraShotLink or
                OrbitalRewardKind.RigShred or OrbitalRewardKind.RigEnergy) return false;
            // GDD Directed Station: new run offers are ranged only; legacy earned parts remain readable.
            if (kind is OrbitalRewardKind.Saw or OrbitalRewardKind.ContactDamage or OrbitalRewardKind.ContactSize) return false;
            if (build.HasPermanentField && kind == OrbitalRewardKind.RigExpansion) return false;
            if (GetRigPart(kind) is not TelekineticPart part) return true;
            if (build.HasPermanentField && !build.CanFitFootprint(part)) return false;
            if (TelekineticRig.WeaponKind(part)) return true;

            // Placement is free during the reward pause. Count owned weapons, including
            // duplicate types in reserve, independently of the current grid geometry.
            int needed = part == TelekineticPart.Link ? 2 : 1;
            foreach (var item in build.Items.Concat(build.Reserve))
                if (TelekineticRig.Affects(part, item) && --needed == 0) return true;
            return false;
        }

        private static bool HasSaw(TelekineticBuild build) =>
            build.Items.Concat(build.Reserve).Any(item => item.Kind == TelekineticPart.Saw);

        private static bool RigSupported(OrbitalRewardKind kind) => GetRigPart(kind).HasValue || kind is
            OrbitalRewardKind.RigExpansion or OrbitalRewardKind.MaxHealth or OrbitalRewardKind.MoveSpeed or
            OrbitalRewardKind.ContactDamage or OrbitalRewardKind.ContactSize;

        private static IOrderedEnumerable<OrbitalRewardData> OrderRigCards(IEnumerable<OrbitalRewardData> rewards) =>
            rewards.OrderBy(reward => reward.CardType).ThenBy(reward =>
                reward.CardType == RigRewardCardType.Weapon ? GetRigPart(reward.RewardKind) : null);

        private void CreateRigDefinitions()
        {
            Add(OrbitalRewardKind.RigExpansion, "reward.rig.card.expansionTitle", "reward.rig.card.expansion", config.RingWeight, false);
            foreach (OrbitalRewardKind kind in Enum.GetValues(typeof(OrbitalRewardKind)))
            {
                if (kind < OrbitalRewardKind.RigEnergy || GetRigPart(kind) is not TelekineticPart part) continue;
                Add(kind, TelekineticBuild.Label(part), "reward.rig.card." + part, config.ModuleWeight, false);
            }
        }

        private static void RefreshRigCard(OrbitalRewardData reward, TelekineticBuild build)
        {
            var localization = LocalizationService.EnsureExists();
            if (GetRigPart(reward.RewardKind) is TelekineticPart part)
            {
                bool weapon = TelekineticRig.WeaponKind(part);
                reward.upgradeName = TelekineticBuild.DisplayNameKey(part);
                reward.CompactDescription = GetPartDescription(part, localization);
                reward.RequiresArenaSelection = weapon;
                // All earned parts are level I. The new copy can always be donated from reserve.
                reward.CanPairWithOwnedPart = build.HasPermanentField && build.Items.Concat(build.Reserve)
                    .Any(item => item.Kind == part && item.SupportsQuality && item.Level == 1);
                reward.CardType = weapon ? RigRewardCardType.Weapon : RigRewardCardType.Module;
                if (build.HasPermanentField && !HasFreePlacement(build, part))
                    reward.CardDetail = localization.Get("reward.rig.card.toReserve");
                return;
            }

            if (reward.RewardKind == OrbitalRewardKind.RigExpansion)
            {
                int size = build.AvailableRadius * 2 + 1;
                int next = Math.Min(TelekineticBuild.Radius, build.AvailableRadius + 1) * 2 + 1;
                reward.upgradeName = "reward.rig.card.expansionTitle";
                reward.CompactDescription = string.Format(localization.Get("reward.rig.card.expansion"), size, next);
                reward.CardType = RigRewardCardType.Construction;
                return;
            }

            reward.CompactDescription = reward.RewardKind switch
            {
                OrbitalRewardKind.MaxHealth => string.Format(localization.Get("reward.rig.card.health"),
                    ProductionUpgradeProfiles.MaxHealthBonus(1)),
                OrbitalRewardKind.MoveSpeed => string.Format(localization.Get("reward.rig.card.movement"),
                    (ProductionUpgradeProfiles.MoveSpeedMultiplier(1) - 1f) * 100f),
                OrbitalRewardKind.ContactDamage => localization.Get("reward.rig.card.contactDamage"),
                OrbitalRewardKind.ContactSize => localization.Get("reward.rig.card.contactSize"),
                _ => null
            };
            if (reward.CompactDescription == null) return;

            reward.CardType = RigRewardCardType.Upgrade;
            if ((reward.RewardKind is OrbitalRewardKind.ContactDamage or OrbitalRewardKind.ContactSize) &&
                !HasSaw(build))
                reward.CardDetail = localization.Get("reward.rig.card.noContactWeapon");
        }

        // This is a presentation hint, not an eligibility gate: a player may still rearrange the loadout.
        private static bool HasFreePlacement(TelekineticBuild build, TelekineticPart part)
        {
            for (int y = -TelekineticBuild.Radius; y <= TelekineticBuild.Radius; y++)
                for (int x = -TelekineticBuild.Radius; x <= TelekineticBuild.Radius; x++)
                    for (int turns = 0; turns < 4; turns++)
                        if (build.CanPlace(part, new UnityEngine.Vector2Int(x, y), turns)) return true;
            return false;
        }

        private static string GetPartDescription(TelekineticPart part, LocalizationService localization)
        {
            var text = localization.Get("reward.rig.card." + part);
            var rig = OrbitalPresentationConfig.Active.TelekineticRigPrefab;
            var tuning = rig.Modules;
            return part switch
            {
                TelekineticPart.Shotgun => string.Format(text, rig.Shotgun.Pellets),
                TelekineticPart.DMG => string.Format(text, (tuning.DamageMultiplier - 1f) * 100f),
                TelekineticPart.FR => string.Format(text, (tuning.RapidMultiplier - 1f) * 100f),
                TelekineticPart.Energy => string.Format(text, 1f + tuning.EnergyBonus),
                TelekineticPart.Pierce => string.Format(text, tuning.PierceBodies),
                TelekineticPart.Splash => string.Format(text, tuning.SplashDamageFraction * 100f),
                TelekineticPart.Chain => string.Format(text, TelekineticRig.ChainMaxJumps, tuning.ChainDamageFraction * 100f),
                TelekineticPart.Crit => string.Format(text, tuning.CritMultiplier),
                TelekineticPart.Slow => string.Format(text, tuning.SlowSeconds, (1f - tuning.SlowMultiplier) * 100f),
                TelekineticPart.Echo => string.Format(text, tuning.EchoDelay, TelekineticModuleTuning.EchoFraction(1) * 100f),
                TelekineticPart.Link => string.Format(text, TelekineticModuleTuning.LinkSeconds, TelekineticModuleTuning.LinkFraction(1) * 100f),
                _ => text
            };
        }
    }
}
