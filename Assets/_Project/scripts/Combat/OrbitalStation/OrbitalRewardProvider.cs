using System;
using System.Collections.Generic;
using RewardRandom = GameplayRandom.RewardRandom;
using System.Linq;
using Subject42.Combat.Telekinetic;
using UnityEngine;

namespace Subject42.Combat.OrbitalStation
{
    public enum OrbitalRewardKind
    {
        Pistol = 0,
        ArcEmitter = 3,
        LinkPair = 4,
        RingSpeed = 5,
        RingPower = 6,
        AddMount = 7,
        // Serialized reward ID 8 is retired (Core I–III). Never reuse it.
        LinkMatrix = 9,
        MaxHealth = 10,
        MoveSpeed = 11,
        ModuleDamage = 12,
        NewRing = 13,
        RingCapacity = 14,
        Sniper = 15,
        Shotgun = 16,
        Saw = 17,
        ShootingDamage = 18,
        ShootingRate = 19,
        ContactDamage = 20,
        ContactSize = 21,
        DamageLink = 22,
        FireRateLink = 23,
        ExtraShotLink = 24,
        RicochetLink = 25,
        RigExpansion = 26, RigEnergy = 27, RigPierce = 29, RigSplash = 30,
        RigChain = 31, RigCrit = 32, RigSlow = 33, RigShred = 34, RigKnock = 35, RigEcho = 36,
        // Reward ID 37 is retired.
    }

    internal enum RigRewardCardType { None, Weapon, Module, Upgrade, Construction }

    public sealed class OrbitalRewardData : UpgradeData
    {
        public OrbitalRewardKind RewardKind;
        public UpgradeData BodyUpgrade;
        public float Weight;
        public bool RequiresArenaSelection;
        public bool InNormalPool;
        internal OrbitalRewardProvider PresentationOwner;
        internal RigRewardCardType CardType;
        internal string CompactDescription;
        internal string CardDetail;
        internal bool CanPairWithOwnedPart;
    }

    public sealed partial class OrbitalRewardProvider : IDisposable
    {
        private readonly OrbitalProgressionConfig config;
        private readonly List<OrbitalRewardData> definitions = new();
        private readonly UpgradeData maxHealthUpgrade;
        private readonly UpgradeData moveSpeedUpgrade;

        public OrbitalRewardProvider(UpgradeData[] legacyUpgrades,
            OrbitalProgressionConfig progressionConfig = null)
        {
            config = progressionConfig ?? OrbitalProgressionConfig.Default;
            maxHealthUpgrade = Find(legacyUpgrades, UpgradeType.MaxHealthFlat);
            moveSpeedUpgrade = Find(legacyUpgrades, UpgradeType.MoveSpeedPercent);
            CreateDefinitions();
            CreateRigDefinitions();
        }

        public List<UpgradeData> BuildChoices(int count, bool offerNewRing = false)
            => BuildChoices(count, RunStateManager.Instance?.OrbitalStationState,
                RunStateManager.Instance?.ItemSlots, offerNewRing, RunStateManager.Instance?.CurrentLevel ?? 1);

        public List<UpgradeData> BuildChoices(int count, OrbitalRunState state,
            RunItemSlots slots, bool offerNewRing = false, int sector = 1)
        {
            List<OrbitalRewardData> pool = GetEligibleNormalRewards(state, slots)
                .Cast<OrbitalRewardData>().ToList();
            List<UpgradeData> result = new();
            if (state?.UsesTelekineticRig == true && pool.Count > 0)
            {
                var build = state.Telekinetic;
                // Expansion is a deliberate choice, never the automatic result of a chest spin.
                if (count >= 3 && CanOfferExpansion(build, sector))
                    result.Add(definitions.Single(d => d.RewardKind == OrbitalRewardKind.RigExpansion));
                TakeCard(RigRewardCardType.Weapon);
                TakeCard(RigRewardCardType.Module);
                if (count >= 3 && result.Count < 3) TakeCard(RigRewardCardType.Upgrade);

                void TakeCard(RigRewardCardType type)
                {
                    if (result.Count >= count) return;
                    var candidates = pool.Where(card => card.CardType == type).ToList();
                    if (candidates.Count == 0) return;
                    if (type == RigRewardCardType.Weapon && build.Items.Concat(build.Reserve).Count(item => item.IsWeapon) < 2)
                    {
                        var missing = candidates.Where(card => !build.Items.Concat(build.Reserve)
                            .Any(item => item.Kind == GetRigPart(card.RewardKind))).ToList();
                        if (missing.Count > 0) candidates = missing;
                    }
                    // The first two useful modules should teach a visibly stronger gun,
                    // without granting anything outside the original eligible pool.
                    if (type == RigRewardCardType.Module && build.HasPermanentField && sector <= 2)
                    {
                        var owned = build.Items.Concat(build.Reserve)
                            .Where(item => !item.IsWeapon && item.Kind != TelekineticPart.Frame).Select(item => item.Kind).ToArray();
                        if (owned.Length < 2)
                        {
                            var missingAmplifiers = candidates.Where(card => GetRigPart(card.RewardKind) is TelekineticPart part &&
                                part is TelekineticPart.DMG or TelekineticPart.FR && !owned.Contains(part)).ToList();
                            if (missingAmplifiers.Count > 0) candidates = missingAmplifiers;
                        }
                    }
                    var selected = Draw(candidates);
                    result.Add(selected);
                    pool.Remove(selected);
                }
            }
            if (count > 0 && offerNewRing && state != null && !state.UsesSegmentedOrbit && state.CanAddRing(out _))
                result.Add(definitions.Find(d => d.RewardKind == OrbitalRewardKind.NewRing));
            while (result.Count < count && pool.Count > 0)
            {
                var selected = Draw(pool);
                result.Add(selected);
                pool.Remove(selected);
            }
            return state?.UsesTelekineticRig == true
                ? OrderRigCards(result.Cast<OrbitalRewardData>()).Cast<UpgradeData>().ToList()
                : result;
        }

        // Sector categories use the same usable part pool as XP and chest rewards.
        internal List<UpgradeData> BuildRoutePartChoices(int count, bool weapon)
        {
            var category = weapon ? RigRewardCardType.Weapon : RigRewardCardType.Module;
            var pool = GetEligibleNormalRewards().OfType<OrbitalRewardData>()
                .Where(card => card.CardType == category).ToList();
            var result = new List<UpgradeData>();
            while (result.Count < count && pool.Count > 0)
            {
                var selected = Draw(pool);
                result.Add(selected);
                pool.Remove(selected);
            }
            return OrderRigCards(result.Cast<OrbitalRewardData>()).Cast<UpgradeData>().ToList();
        }

        private static OrbitalRewardData Draw(List<OrbitalRewardData> pool)
        {
            float roll = RewardRandom.value * pool.Sum(value => Mathf.Max(.01f, value.Weight));
            foreach (var card in pool)
            {
                roll -= Mathf.Max(.01f, card.Weight);
                if (roll <= 0) return card;
            }
            return pool[pool.Count - 1];
        }

        public static bool IsDemoReward(OrbitalRewardKind kind) =>
            Enum.IsDefined(typeof(OrbitalRewardKind), kind) &&
            kind is not (OrbitalRewardKind.ModuleDamage or OrbitalRewardKind.LinkMatrix);

        // One mapping shared by eligibility, presentation and target application.
        public static OrbitalModuleKind? GetModuleKind(OrbitalRewardKind kind) => kind switch
        {
            OrbitalRewardKind.Pistol => OrbitalModuleKind.Pistol,
            OrbitalRewardKind.Sniper => OrbitalModuleKind.Sniper,
            OrbitalRewardKind.Saw => OrbitalModuleKind.Saw,
            OrbitalRewardKind.Shotgun => OrbitalModuleKind.Shotgun,
            OrbitalRewardKind.ArcEmitter => OrbitalModuleKind.ArcEmitter,
            OrbitalRewardKind.LinkPair => OrbitalModuleKind.LinkNode,
            _ => null
        };

        public static SegmentedLinkKind? GetSegmentedLinkKind(OrbitalRewardKind kind) => kind switch
        {
            OrbitalRewardKind.DamageLink => SegmentedLinkKind.Damage,
            OrbitalRewardKind.FireRateLink => SegmentedLinkKind.FireRate,
            OrbitalRewardKind.ExtraShotLink => SegmentedLinkKind.ExtraShot,
            OrbitalRewardKind.RicochetLink => SegmentedLinkKind.Ricochet,
            _ => null
        };

        private static bool IsInActivePool(OrbitalRewardData reward, OrbitalRunState state)
        {
            if (!reward.InNormalPool && reward.RewardKind != OrbitalRewardKind.NewRing) return false;
            return IsSupportedByState(reward.RewardKind, state) &&
                (state?.UsesTelekineticRig != true || IsUsefulRigReward(reward.RewardKind, state.Telekinetic));
        }

        internal static bool IsSupportedByState(OrbitalRewardKind kind, OrbitalRunState state) =>
            Enum.IsDefined(typeof(OrbitalRewardKind), kind) &&
            (state?.UsesTelekineticRig==true ? RigSupported(kind) : kind<OrbitalRewardKind.RigExpansion) &&
            (GetModuleKind(kind) is not OrbitalModuleKind module || state == null ||
                state.IsWeaponAvailable(module) &&
                (state.Telekinetic?.HasPermanentField != true || !IsLockedRangedWeapon(module))) &&
            (state?.UsesSegmentedOrbit == true
                ? kind is not (OrbitalRewardKind.RingSpeed or OrbitalRewardKind.RingPower or OrbitalRewardKind.RingCapacity or
                    OrbitalRewardKind.ArcEmitter or OrbitalRewardKind.LinkPair or OrbitalRewardKind.LinkMatrix or OrbitalRewardKind.ModuleDamage)
                : !GetSegmentedLinkKind(kind).HasValue);

        public bool IsEligible(OrbitalRewardKind kind) =>
            IsEligible(kind, RunStateManager.Instance?.OrbitalStationState, RunStateManager.Instance?.ItemSlots);

        public bool IsEligible(OrbitalRewardKind kind, OrbitalRunState state, RunItemSlots slots) =>
            GetEligibleDefinitions(state, slots).Any(value => value.RewardKind == kind);

        public OrbitalRewardData GetDefinition(OrbitalRewardKind kind) =>
            GetDefinition(kind, RunStateManager.Instance?.OrbitalStationState);

        public OrbitalRewardData GetDefinition(OrbitalRewardKind kind, OrbitalRunState state)
        {
            if (state?.UsesTelekineticRig==true && kind==OrbitalRewardKind.NewRing) kind=OrbitalRewardKind.RigExpansion;
            RefreshPresentation(state);
            return definitions.Find(value => value.RewardKind == kind);
        }

        public IReadOnlyList<OrbitalRewardKind> GetEligibleKinds() =>
            GetEligibleDefinitions(RunStateManager.Instance?.OrbitalStationState,
                RunStateManager.Instance?.ItemSlots, demoOnly: true).Select(value => value.RewardKind).ToArray();

        public IReadOnlyList<UpgradeData> GetEligibleNormalRewards() =>
            GetEligibleNormalRewards(RunStateManager.Instance?.OrbitalStationState,
                RunStateManager.Instance?.ItemSlots);

        public IReadOnlyList<UpgradeData> GetEligibleNormalRewards(OrbitalRunState state, RunItemSlots slots)
        {
            RefreshPresentation(state);
            return GetEligibleDefinitions(
                    state,
                    slots,
                    demoOnly: true)
                .Where(value => value.RewardKind != OrbitalRewardKind.RigExpansion &&
                    (value.RewardKind != OrbitalRewardKind.NewRing || state.UsesSegmentedOrbit))
                .Cast<UpgradeData>()
                .ToArray();
        }

        public string GetEligibilitySummary()
        {
            OrbitalRunState state = RunStateManager.Instance?.OrbitalStationState;
            int free = state?.FreeBuiltMounts ?? 0;
            return $"free={free}; eligible=[{string.Join(",", GetEligibleKinds())}]";
        }

        public void Dispose()
        {
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i] != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(definitions[i]);
                    else UnityEngine.Object.DestroyImmediate(definitions[i]);
                }
            definitions.Clear();
        }

        private List<OrbitalRewardData> GetEligibleDefinitions(OrbitalRunState state,
            RunItemSlots slots, bool demoOnly = false)
        {
            if (state == null || !state.Validate(out _))
                return new List<OrbitalRewardData>();
            int freeMounts = state.FreeBuiltMounts;
            List<OrbitalRewardData> result = new();
            for (int i = 0; i < definitions.Count; i++)
            {
                OrbitalRewardData reward = definitions[i];
                if (demoOnly ? !IsInActivePool(reward, state) : !IsSupportedByState(reward.RewardKind, state)) continue;
                OrbitalModuleKind? moduleKind = GetModuleKind(reward.RewardKind);
                bool eligible = state.UsesTelekineticRig && GetRigPart(reward.RewardKind).HasValue ? true :
                    state.UsesTelekineticRig && reward.RewardKind==OrbitalRewardKind.RigExpansion ? !state.Telekinetic.HasPermanentField && state.Telekinetic.AvailableRadius<Subject42.Combat.Telekinetic.TelekineticBuild.Radius : GetSegmentedLinkKind(reward.RewardKind).HasValue ? state.UsesSegmentedOrbit : moduleKind.HasValue
                    ? freeMounts >= (moduleKind.Value == OrbitalModuleKind.LinkNode ? 2 : 1)
                    : reward.RewardKind switch
                {
                    OrbitalRewardKind.ShootingDamage or OrbitalRewardKind.ShootingRate or
                    OrbitalRewardKind.ContactDamage or OrbitalRewardKind.ContactSize => state.CanUpgradeCategory(reward.RewardKind),
                    OrbitalRewardKind.NewRing => state.CanAddRing(out _),
                    OrbitalRewardKind.ModuleDamage => state.Modules.Any(module =>
                        state.CanUpgradeModuleDamage(module.StableModuleId, out _)),
                    OrbitalRewardKind.RingSpeed => state.Rings.Any(ring =>
                        state.CanTargetRingReward(OrbitalRewardKind.RingSpeed, ring.StableRingId)),
                    OrbitalRewardKind.RingPower => state.Rings.Any(ring =>
                        state.CanTargetRingReward(OrbitalRewardKind.RingPower, ring.StableRingId)),
                    OrbitalRewardKind.AddMount => state.Rings.Any(ring =>
                        state.CanTargetRingReward(OrbitalRewardKind.AddMount, ring.StableRingId)),
                    OrbitalRewardKind.RingCapacity => state.Rings.Any(ring =>
                        state.CanTargetRingReward(OrbitalRewardKind.RingCapacity, ring.StableRingId)),
                    OrbitalRewardKind.LinkMatrix => state.CanUpgradeLinkMatrix(out _),
                    OrbitalRewardKind.MaxHealth => CanTakeBody(
                        reward.BodyUpgrade, slots),
                    OrbitalRewardKind.MoveSpeed => CanTakeBody(
                        reward.BodyUpgrade, slots),
                    _ => false
                };
                if (eligible)
                    result.Add(reward);
            }
            return result;
        }

        private void CreateDefinitions()
        {
            Add(OrbitalRewardKind.NewRing, "reward.newRing",
                "reward.newRingDescription", config.RingWeight, false, normalPool: false);
            Add(OrbitalRewardKind.Pistol, "reward.gun",
                "reward.gunDescription",
                config.ModuleWeight, true);
            Add(OrbitalRewardKind.Saw, "reward.saw",
                "reward.sawDescription",
                config.ModuleWeight, true);
            Add(OrbitalRewardKind.Shotgun, "reward.shotgun",
                "reward.shotgunDescription",
                config.ModuleWeight, true);
            Add(OrbitalRewardKind.Sniper, "reward.sniper", "reward.sniperDescription", config.ModuleWeight, true);
            Add(OrbitalRewardKind.DamageLink, "reward.linkDamage", "reward.linkDamageDescription", config.ModuleWeight, false);
            Add(OrbitalRewardKind.FireRateLink, "reward.linkRate", "reward.linkRateDescription", config.ModuleWeight, false);
            Add(OrbitalRewardKind.ExtraShotLink, "reward.linkExtra", "reward.linkExtraDescription", config.ModuleWeight, false);
            Add(OrbitalRewardKind.RicochetLink, "reward.linkRicochet", "reward.linkRicochetDescription", config.ModuleWeight, false);
            Add(OrbitalRewardKind.ShootingDamage, "reward.shootingDamage", "reward.shootingDamageDescription", config.SubjectWeight, false);
            Add(OrbitalRewardKind.ShootingRate, "reward.shootingRate", "reward.shootingRateDescription", config.SubjectWeight, false);
            Add(OrbitalRewardKind.ContactDamage, "reward.contactDamage", "reward.contactDamageDescription", config.SubjectWeight, false);
            Add(OrbitalRewardKind.ContactSize, "reward.contactSize", "reward.contactSizeDescription", config.SubjectWeight, false);
            Add(OrbitalRewardKind.ArcEmitter, "reward.arc",
                "reward.arcDescription",
                config.ModuleWeight, true);
            Add(OrbitalRewardKind.LinkPair, "reward.link",
                "reward.linkDescription",
                config.LinkPairWeight, true);
            Add(OrbitalRewardKind.ModuleDamage, "reward.damage",
                "reward.damageDescription",
                config.ModuleWeight, true, normalPool: false);
            Add(OrbitalRewardKind.RingSpeed, "reward.speed",
                "reward.speedDescription",
                config.RingWeight, true);
            Add(OrbitalRewardKind.RingPower, "reward.power",
                "reward.powerDescription",
                config.RingWeight, true);
            Add(OrbitalRewardKind.AddMount, "reward.mount",
                "reward.mountDescription",
                config.RingWeight, true);
            Add(OrbitalRewardKind.RingCapacity, "reward.capacity",
                "reward.capacityDescription", config.RingWeight, true);
            Add(OrbitalRewardKind.LinkMatrix, "reward.matrix",
                "reward.matrixDescription",
                config.LinkMatrixWeight, false, normalPool: false);
            Add(OrbitalRewardKind.MaxHealth, "reward.health",
                string.Format(LocalizationService.EnsureExists().Get("reward.healthDescription"), ProductionUpgradeProfiles.MaxHealthBonus(1), RunItemSlots.MaxItemLevel),
                config.SubjectWeight, false, maxHealthUpgrade);
            Add(OrbitalRewardKind.MoveSpeed, "reward.movement",
                string.Format(LocalizationService.EnsureExists().Get("reward.movementDescription"), (ProductionUpgradeProfiles.MoveSpeedMultiplier(1) - 1f) * 100f, RunItemSlots.MaxItemLevel),
                config.SubjectWeight, false, moveSpeedUpgrade);
        }

        internal void RefreshPresentation(OrbitalRunState state)
        {
            foreach (var definition in definitions)
            {
                definition.CardType = RigRewardCardType.None;
                definition.CompactDescription = null;
                definition.CardDetail = null;
                definition.CanPairWithOwnedPart = false;
                if (state?.UsesTelekineticRig==true)
                {
                    RefreshRigCard(definition, state.Telekinetic);
                    continue;
                }
                bool segmented = state?.UsesSegmentedOrbit == true;
                if (definition.RewardKind == OrbitalRewardKind.Pistol)
                {
                    definition.upgradeName = "reward.gun";
                    definition.description = segmented ? "reward.segmentedGunDescription" : "reward.gunDescription";
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (segmented && state.MissReturnPistolExperiment)
                    {
                        definition.upgradeName = "reward.missReturnPistol";
                        definition.description = "reward.missReturnPistolDescription";
                    }
#endif
                }
                if (definition.RewardKind == OrbitalRewardKind.Shotgun)
                {
                    definition.upgradeName = "reward.shotgun";
                    definition.description = segmented ? "reward.segmentedShotgunDescription" : "reward.shotgunDescription";
                }
                if (definition.RewardKind == OrbitalRewardKind.Saw)
                {
                    definition.upgradeName = "reward.saw";
                    definition.description = segmented ? "reward.segmentedSawDescription" : "reward.sawDescription";
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    if (segmented && state.PulsedSawExperiment)
                    {
                        definition.upgradeName = "reward.pulsedSaw";
                        definition.description = "reward.pulsedSawDescription";
                    }
#endif
                }
                if (definition.RewardKind == OrbitalRewardKind.Sniper)
                    definition.description = segmented ? "reward.segmentedSniperDescription" : "reward.sniperDescription";
                if (definition.RewardKind == OrbitalRewardKind.NewRing)
                {
                    definition.upgradeName = segmented ? "reward.unlockOrbit" : "reward.newRing";
                    definition.description = segmented ? "reward.unlockOrbitDescription" : "reward.newRingDescription";
                }
                if (definition.RewardKind == OrbitalRewardKind.AddMount)
                {
                    definition.upgradeName = segmented ? "reward.weaponCapacity" : "reward.mount";
                    definition.RequiresArenaSelection = !segmented;
                    if (segmented)
                    {
                        definition.description = string.Format(LocalizationService.EnsureExists().Get("reward.weaponCapacityDescription"),
                            state.SegmentedWeaponLimit, Math.Min(OrbitalRunState.MaxSegmentedWeapons, state.SegmentedWeaponLimit + 1));
                        continue;
                    }
                }
                if (definition.RewardKind == OrbitalRewardKind.MaxHealth)
                    definition.description = string.Format(LocalizationService.EnsureExists().Get("reward.healthDescription"), ProductionUpgradeProfiles.MaxHealthBonus(1), RunItemSlots.MaxItemLevel);
                if (definition.RewardKind == OrbitalRewardKind.MoveSpeed)
                    definition.description = string.Format(LocalizationService.EnsureExists().Get("reward.movementDescription"), (ProductionUpgradeProfiles.MoveSpeedMultiplier(1) - 1f) * 100f, RunItemSlots.MaxItemLevel);
                if (definition.RewardKind is not (OrbitalRewardKind.RingPower or OrbitalRewardKind.RingSpeed or
                    OrbitalRewardKind.AddMount or OrbitalRewardKind.RingCapacity)) continue;
                var ring = state?.Rings.FirstOrDefault(r => state.CanTargetRingReward(definition.RewardKind, r.StableRingId));
                string target = ring == null ? LocalizationService.EnsureExists().Get("reward.selectRing") : string.Format(LocalizationService.EnsureExists().Get("reward.ringTarget"), ring.Order + 1);
                definition.description = definition.RewardKind switch
                {
                    OrbitalRewardKind.AddMount => LocalizationService.EnsureExists().Get("reward.mountDetail") + target +
                        (ring == null ? "" : $"{ring.MountCount}/{ring.MountCapacity} → {ring.MountCount + 1}/{ring.MountCapacity}"),
                    OrbitalRewardKind.RingCapacity => LocalizationService.EnsureExists().Get("reward.capacityDetail") + target +
                        (ring == null ? "" : $"{ring.MountCapacity} → {ring.MountCapacity + 1}"),
                    OrbitalRewardKind.RingPower => LocalizationService.EnsureExists().Get("reward.powerDetail") + target +
                        (ring == null ? "" : $"×{ring.PowerMultiplier:0.00} → ×{ring.PowerMultiplier * (1f + config.PowerIncrement):0.00}"),
                    _ => LocalizationService.EnsureExists().Get("reward.speedDetail") + target +
                        (ring == null ? "" : $"×{Mathf.Pow(1f + config.SpeedIncrement, ring.SpeedUpgradeLevel):0.00} → ×{Mathf.Pow(1f + config.SpeedIncrement, ring.SpeedUpgradeLevel + 1):0.00}")
                };
            }

        }

        private void Add(OrbitalRewardKind kind, string title,
            string description, float weight, bool arena,
            UpgradeData bodyUpgrade = null, bool normalPool = true)
        {
            OrbitalRewardData data =
                ScriptableObject.CreateInstance<OrbitalRewardData>();
            data.hideFlags = HideFlags.HideAndDontSave;
            data.name = $"Orbital Reward {kind}";
            data.upgradeName = title;
            data.description = description;
            data.category = arena || GetSegmentedLinkKind(kind).HasValue ? UpgradeCategory.Behavior : UpgradeCategory.Numeric;
            data.upgradeType = UpgradeType.OrbitalReward;
            data.RewardKind = kind;
            data.EffectCategory = GetEffectCategory(kind);
            data.PresentationOwner = this;
            data.BodyUpgrade = bodyUpgrade;
            data.Weight = weight;
            data.RequiresArenaSelection = arena;
            data.InNormalPool = normalPool;
            definitions.Add(data);
        }

        public static OrbitalUpgradeCategory GetEffectCategory(OrbitalRewardKind kind)
        {
            if (GetModuleKind(kind) is OrbitalModuleKind module) return OrbitalCategories.ForModule(module);
            if (GetSegmentedLinkKind(kind).HasValue) return OrbitalUpgradeCategory.Shooting;
            return kind switch
            {
                OrbitalRewardKind.ShootingDamage or OrbitalRewardKind.ShootingRate or OrbitalRewardKind.ModuleDamage => OrbitalUpgradeCategory.Shooting,
                OrbitalRewardKind.ContactDamage or OrbitalRewardKind.ContactSize or OrbitalRewardKind.LinkMatrix => OrbitalUpgradeCategory.Contact,
                OrbitalRewardKind.MaxHealth or OrbitalRewardKind.MoveSpeed => OrbitalUpgradeCategory.Character,
                _ => OrbitalUpgradeCategory.Orbits
            };
        }

        private static UpgradeData Find(UpgradeData[] source, UpgradeType type)
        {
            if (source == null)
                return null;
            return Array.Find(source, value => value != null &&
                value.upgradeType == type);
        }

        private static bool CanTakeBody(UpgradeData upgrade, RunItemSlots slots)
        {
            return upgrade != null && (slots == null || slots.CanAccept(upgrade));
        }

        // The bunker is the source of truth for new ranged weapon eligibility.
        public static bool IsLockedRangedWeapon(OrbitalModuleKind kind) =>
            (kind is OrbitalModuleKind.Pistol or OrbitalModuleKind.Shotgun or OrbitalModuleKind.Sniper) &&
            !IsModuleUnlocked(kind);

        public static bool IsModuleUnlocked(OrbitalModuleKind kind) =>
            BunkerStationProgressionService.GetStoredLevel(BunkerStationId.Weapon) >=
            GetRequiredWeaponStationLevel(kind);

        public static int GetRequiredWeaponStationLevel(
            OrbitalModuleKind kind) => kind switch
        {
            OrbitalModuleKind.Saw => 2,
            OrbitalModuleKind.Sniper => 3,
            _ => 1
        };
    }
}
