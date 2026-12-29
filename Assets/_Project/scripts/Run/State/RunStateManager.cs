using System.Collections.Generic;
using UnityEngine;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;

public enum RunSceneCleanupPhase { Rewards, Gameplay }

/// <summary>
/// Persistent state of the current run. Stores data, not scene objects.
/// New gameplay scenes can be reloaded safely, then this state is applied to the newly spawned player.
/// </summary>
public sealed class RunStateManager : MonoBehaviour
{
    public static event System.Action<RunConfig, RunEndReason, bool> RunFinished;
    public static event System.Action<RunConfig, int, WorldEvent, string> ContentEventCompleted;
    public void ReportCompletedEvent(WorldEvent source, string tag)
    {
        if (runEnded || SuppressPersistentProgress) return;
        if (CurrentConfig.IsEscapeFinal && source != null && source == CurrentConfig.RequiredFinalEvent &&
            (string.IsNullOrEmpty(CurrentConfig.RequiredFinalEventTag) || tag == CurrentConfig.RequiredFinalEventTag))
            FinalEventCompleted = true;
        ContentEventCompleted?.Invoke(CurrentConfig, RunId, source, tag);
    }
    public bool FinalEventCompleted { get; private set; }
    public bool FinalObjectiveSatisfied => !CurrentConfig.IsEscapeFinal || FinalEventCompleted;
    public RunConfig CurrentConfig { get; private set; } = RunConfig.Default;
    public ExpeditionTaskRun Expedition { get; private set; }
    // Called by the real scene-stat stream and completed-location boundary.
    public void RefreshExpeditionProgress()
    {
        if (runEnded || SuppressPersistentProgress || TutorialController.IsTutorialSector ||
            PlayerRuntimeReference.PlayerHealth is { IsDead: true }) return;
        Expedition?.Observe(GetCurrentRunKills(), GetCurrentRunTime(), completedLevels);
    }
    public static RunStateManager Instance { get; private set; }
    public event System.Action CurrentRewardChanged;

    public CharacterData SelectedCharacter { get; private set; }
    public WeaponData SelectedWeapon { get; private set; }
    public AnomalyStabilizerData CurrentAnomalyStabilizer { get; private set; }
    public AnomalyRunModifiers AnomalyModifiers { get; private set; } =
        AnomalyRunModifiers.None;
    public int CurrentLevel => CurrentSector?.SectorNumber ?? RunRoute.FirstSector;
    public int CurrentDepthId { get; private set; } = DepthCatalog.SurfaceId;

    public RunSector CurrentSector { get; private set; }
    public RunRouteGraph RouteGraph { get; internal set; }
    private RunRouteGraph entryGraph;
    private RouteNode entryNode;
    private readonly List<RouteNode> routePath = new();
    internal IReadOnlyList<RouteNode> RoutePath => routePath;

    private readonly List<UpgradeData> pickedUpgrades = new();
    private readonly RunItemSlots itemSlots = new();
    private readonly AnomalyInventory anomalyInventory = new();

    private float threatValue;
    private float threatElapsedTime;

    private bool hasHealthSnapshot;
    private float savedCurrentHealth;
    private float savedMaxHealth;

    private bool hasExperienceSnapshot;
    private int savedXpLevel = 1;
    private int savedCurrentExp;

    private bool upgradesAppliedToCurrentScene;

    private int accumulatedKills;
    private float accumulatedKillRewardUnits;
    private float accumulatedRunTime;
    private int completedLevels;
    private float completedLevelRewardMultiplierTotal;
    private int lastCompletedSectorNumber;
    private int productionRewardChestSectorNumber;
    private bool productionRewardChestSpawned;

    private int lastCommittedStatsId;
    private bool runEnded = true;
    private bool lifecycleBusy;
    private bool developmentRun;
    private readonly List<System.Action> rewardCleanup = new();
    private readonly List<System.Action> sceneCleanup = new();

    private RunSummary lastRunSummary;
    private int orbitalRunSequence;

    public OrbitalRunState OrbitalStationState { get; private set; }

    private StageProfileData startingStageProfile;
    private WorldRuleData startingWorldRule;
    private LocalAnomalyData startingLocalAnomaly;

    public IReadOnlyList<UpgradeData> PickedUpgrades => pickedUpgrades;
    public RunItemSlots ItemSlots => itemSlots;
    public AnomalyInventory AnomalyInventory => anomalyInventory;
    public float ThreatValue => threatValue;
    public float ThreatElapsedTime => threatElapsedTime;

    public int AccumulatedKills => accumulatedKills;
    public float AccumulatedRunTime => accumulatedRunTime;
    public int CompletedLevels => completedLevels;
    public bool IsRunEnded => runEnded;
    public int RunId => orbitalRunSequence;
    public bool IsDevelopmentRun => developmentRun;
    public TrialSession Trial { get; private set; }
    public bool IsTrialRun => Trial != null;
    // A genuine surface retry repeats the chosen contract; legacy taskless runs must return to the picker.
    public bool CanRetryCurrentRun => IsDevelopmentRun || IsTrialRun || TutorialController.IsTutorialSector ||
        CurrentDepthId != DepthCatalog.SurfaceId || CurrentConfig.ExpeditionTask != null;
    // Surface runtime objects die with their scene. A seamless trial has an explicit, temporary scene-local owner instead.
    public Transform LocalTrialRuntimeRoot { get; private set; }
    public void SetLocalTrialRuntimeRoot(Transform root)
    {
        if (!IsTrialRun || root == null) throw new System.InvalidOperationException("Local trial ownership requires an active trial root.");
        LocalTrialRuntimeRoot = root;
    }
    public bool IsTrainingRun { get; private set; }
    public bool SuppressPersistentProgress => developmentRun || IsTrialRun || IsTrainingRun;
    public void BeginTrainingRun(CharacterData character, StageProfileData stage, WorldRuleData rule, LocalAnomalyData anomaly)
    {
        if (lifecycleBusy) return;
        if (character == null || stage == null || rule == null || anomaly == null || stage.SectorNumber != 1)
            throw new System.ArgumentException("Training requires the authored first-sector configuration.");
        if (!runEnded) EndRun(RunEndReason.ReturnedToBunker, RunId);
        CurrentConfig = RunConfig.Default;
        CurrentDepthId = DepthCatalog.SurfaceId;
        startingStageProfile = stage;
        startingWorldRule = rule;
        startingLocalAnomaly = anomaly;
        BeginNewRunInternal(character, null, null, isTrainingRun: true);
    }
    public bool IsFiringRange { get; private set; }
    public void BeginTrialRun(CharacterData character, StageProfileData stage, WorldRuleData rule, LocalAnomalyData anomaly, bool firingRange = false)
    {
        if (lifecycleBusy) return;
        if (character == null || stage == null || rule == null || anomaly == null || stage.SectorNumber != 1)
            throw new System.ArgumentException("Trial requires the authored first-sector configuration.");
        if (!runEnded) EndRun(RunEndReason.ReturnedToBunker, RunId);
        CurrentConfig = RunConfig.Default;
        CurrentDepthId = DepthCatalog.SurfaceId;
        startingStageProfile = stage;
        startingWorldRule = rule;
        startingLocalAnomaly = anomaly;
        BeginNewRunInternal(character, null, null, isTrialRun: true);
        IsFiringRange = firingRange;
    }

    public bool IsActiveRun(int runId) => !runEnded && !lifecycleBusy && RunId == runId;

    // Scene owners register their existing release API; rewards are cancelled
    // first so drawing/placement cancellation cannot enqueue another choice.
    public void RegisterSceneCleanup(System.Action cleanup,
        RunSceneCleanupPhase phase = RunSceneCleanupPhase.Gameplay)
    {
        if (cleanup == null || lifecycleBusy) return;
        UnregisterSceneCleanup(cleanup);
        (phase == RunSceneCleanupPhase.Rewards ? rewardCleanup : sceneCleanup).Add(cleanup);
    }

    public void UnregisterSceneCleanup(System.Action cleanup)
    {
        rewardCleanup.Remove(cleanup);
        sceneCleanup.Remove(cleanup);
    }

    public bool ReleaseCurrentSector(int expectedRunId)
    {
        if (!IsActiveRun(expectedRunId)) return false;
        lifecycleBusy = true;
        try { ReleaseSceneRuntime(); }
        finally { lifecycleBusy = false; }
        return true;
    }

    private void ReleaseSceneRuntime()
    {
        var rewards = rewardCleanup.ToArray();
        var gameplay = sceneCleanup.ToArray();
        rewardCleanup.Clear();
        sceneCleanup.Clear();
        ReleaseParticipants(rewards);
        ReleaseParticipants(gameplay);
        PlayerRuntimeReference.Clear();
        Time.timeScale = SceneTransitionOverlay.IsTransitioning ? 0f : 1f;
    }

    private static void ReleaseParticipants(System.Action[] participants)
    {
        foreach (var cleanup in participants)
        {
            if (cleanup.Target is Object target && target == null) continue;
            try { cleanup(); }
            catch (System.Exception error) { Debug.LogException(error); }
        }
    }
    public int ExchangeSector { get; private set; }
    public bool ExchangeUsed { get; private set; }

    internal bool CanExchange => !runEnded && !lifecycleBusy && !ExchangeUsed &&
        ExchangeSector is >= 2 and <= 4 && CurrentLevel == ExchangeSector;

    internal bool TryExchange(int id, Subject42.Combat.Telekinetic.TelekineticBuild.ExchangeOffer offer,
        Subject42.Combat.Telekinetic.TelekineticItem payment)
    {
        if (!IsActiveRun(id) || !CanExchange || offer == null ||
            !offer.TryAccept(OrbitalStationState?.Telekinetic, payment)) return false;
        ExchangeUsed = true;
        return true;
    }

    public int ProductionRewardChestSectorNumber =>
        productionRewardChestSectorNumber;
    public bool ProductionRewardChestSpawned => productionRewardChestSpawned;

    public bool ShouldSpawnProductionRewardChest(int sectorNumber) =>
        CurrentDepthId == DepthCatalog.SurfaceId &&
        !productionRewardChestSpawned &&
        sectorNumber == productionRewardChestSectorNumber;

    public bool TryMarkProductionRewardChestSpawned(int sectorNumber)
    {
        if (!ShouldSpawnProductionRewardChest(sectorNumber))
            return false;

        productionRewardChestSpawned = true;
        return true;
    }

    public int GetCurrentRunKills()
    {
        int kills = accumulatedKills;

        if (TryGetUncommittedCurrentSceneStats(out RunStatsManager stats))
            kills += stats.Kills;

        return kills;
    }

    public float GetCurrentRunTime()
    {
        float runTime = accumulatedRunTime;

        if (TryGetUncommittedCurrentSceneStats(out RunStatsManager stats))
            runTime += stats.RunTime;

        return runTime;
    }

    public int GetCurrentGoldReward(RunEndReason endReason)
    {
        if (IsTrainingRun || IsFiringRange) return 0;
        if (IsTrialRun)
        {
            if (developmentRun || endReason == RunEndReason.ReturnedToBunker && !Trial.Result.HasValue) return 0;
            return Mathf.Max(0, ((int)Trial.Elapsed / TrialSession.WaveDuration -
                TrialProgression.BestSeconds / TrialSession.WaveDuration) * TrialProgression.GoldPerMilestone);
        }
        float killRewardUnits = accumulatedKillRewardUnits;
        float runTime = accumulatedRunTime;

        if (TryGetUncommittedCurrentSceneStats(out RunStatsManager stats))
        {
            killRewardUnits += stats.KillRewardUnits;
            runTime += stats.RunTime;
        }

        return Mathf.RoundToInt(CurrentConfig.Gold * RunRewardCalculator.CalculateGold(
            killRewardUnits,
            runTime,
            completedLevelRewardMultiplierTotal,
            endReason
        ));
    }

    private bool TryGetUncommittedCurrentSceneStats(
        out RunStatsManager stats)
    {
        stats = RunStatsManager.Instance;
        return !runEnded && stats != null &&
            stats.GetInstanceID() != lastCommittedStatsId;
    }

    public static RunStateManager EnsureExists()
    {
        if (Instance != null)
            return Instance;

        GameObject go = new GameObject("RunStateManager");
        return go.AddComponent<RunStateManager>();
    }

    public void SetCurrentSector(RunSector sector)
    {
        sector?.ApplyRunConfig(CurrentConfig);
        CurrentSector = sector;
        if (sector?.RouteNode is RouteNode node &&
            (routePath.Count == 0 || routePath[routePath.Count - 1] != node))
            routePath.Add(node);
    }

    public void ClearCurrentSector()
    {
        CurrentSector = null;
        RouteGraph = null;
        routePath.Clear();
    }

    // Strict access: the caller owns diagnostics; absence never starts a run.
    public bool TryGetOrbitalRunState(out OrbitalRunState state, out string error)
    {
        state = OrbitalStationState;
        if (state == null)
        {
            error = "state is missing; start a run explicitly through BeginNewRun";
            return false;
        }
        state.MigrateRetiredModules();
        return state.Validate(out error);
    }

    private OrbitalRunState CreateDefaultOrbitalRunState(CharacterData character = null)
    {
        OrbitalStationState = OrbitalRunState.CreateDefault(orbitalRunSequence,
            character != null && character.orbitalPath == OrbitalPathType.Custom);
        return OrbitalStationState;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // Once assisted, this run cannot pay ordinary progress, even after capture reset.
    public void DebugMarkDevelopmentRun() => developmentRun = true;

    public bool DebugReplaceOrbitalState(OrbitalRunState state)
    {
        if (runEnded || lifecycleBusy || state == null ||
            state.RunId != OrbitalStationState?.RunId || !state.Validate(out _)) return false;
        developmentRun = true;
        OrbitalStationState = state;
        return true;
    }

    public void DebugRestoreThreat(float value, float elapsed)
    {
        SetThreatForDebug(value);
        threatElapsedTime = Mathf.Max(0f, elapsed);
    }

    public OrbitalRunState DebugResetOrbitalRunState()
    {
        developmentRun = true;
        if (runEnded) orbitalRunSequence++;
        runEnded = false;
        Debug.Log("[OrbitalRunState] Explicit development preset: creating default ORBITAL state.", this);
        return CreateDefaultOrbitalRunState();
    }
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        rewardCleanup.Clear();
        sceneCleanup.Clear();
        if (Instance == this) Instance = null;
    }

    public void BeginNewRun(CharacterData character, WeaponData weapon, bool isDevelopmentRun = false)
    {
        BeginNewRun(character, weapon, startingStageProfile, startingWorldRule,
            startingLocalAnomaly, null, CurrentDepthId, isDevelopmentRun);
    }

    private void BeginNewRunInternal(
        CharacterData character,
        WeaponData weapon,
        AnomalyStabilizerData anomalyStabilizer,
        bool isDevelopmentRun = false, RunRouteGraph graph = null, RouteNode entry = null, bool isTrialRun = false, bool isTrainingRun = false)
    {
        if (lifecycleBusy) return;
        if (!runEnded) EndRun(RunEndReason.ReturnedToBunker, RunId);
        developmentRun = isDevelopmentRun;
        Trial = isTrialRun ? new TrialSession() : null;
        IsTrainingRun = isTrainingRun;
        orbitalRunSequence++;
        CreateDefaultOrbitalRunState(character);
        if (!developmentRun)
        {
            // Fixed permanent field is captured once, before the first sector and any bonus.
            OrbitalStationState.EnableTelekineticRig();
            if (!OrbitalStationState.Telekinetic.TrySetPermanentField(PermanentGridProgression.ReadMask()))
                throw new System.InvalidOperationException("The permanent grid cannot contain the starting loadout.");
            // The legacy character weapon applier cannot reach the station's shots.
            // Capture the paid global bonus once, not again on every sector spawn.
            float metaDamage = MetaProgressionManager.GetStoredGlobalDamageMultiplier();
            OrbitalStationState.ShootingDamageMultiplier *= metaDamage;
            OrbitalStationState.ContactDamageMultiplier *= metaDamage;
            if (!IsTrialRun && !IsTrainingRun) ApplyPendingSlotBonus();
        }

        ClearCurrentSector();
        RouteGraph = entryGraph = graph;
        entryNode = entry;
        SelectedCharacter = character;
        // Production Orbital runs always start from OrbitalRunState's Pistol.
        // Keep the legacy parameter for old debug callers, but never persist it.
        SelectedWeapon = null;
        CurrentAnomalyStabilizer = anomalyStabilizer;
        AnomalyModifiers = AnomalyRunModifiers.From(anomalyStabilizer);

        pickedUpgrades.Clear();
        itemSlots.Clear();
        anomalyInventory.Clear();
        threatValue = 0f;
        threatElapsedTime = 0f;

        ClearExperienceSnapshot();
        ClearHealthSnapshot();

        enemyDamage = 0;
        accumulatedKills = 0;
        accumulatedKillRewardUnits = 0f;
        accumulatedRunTime = 0f;
        completedLevels = 0;
        completedLevelRewardMultiplierTotal = 0f;
        lastCompletedSectorNumber = 0;
        productionRewardChestSectorNumber =
            !IsTrialRun && !IsTrainingRun && CurrentDepthId == DepthCatalog.SurfaceId
                ? UnityEngine.Random.Range(1, 4)
                : 0;
        productionRewardChestSpawned = false;

        // Use an independent draw so the exchange never shifts enemy or reward rolls.
        ExchangeSector = productionRewardChestSectorNumber == 0 ? 0 :
            new System.Random(GameplayRandom.IsActive ? GameplayRandom.Seed : System.Guid.NewGuid().GetHashCode()).Next(2, 5);
        ExchangeUsed = false;

        // Restart can begin before the current gameplay scene is unloaded.
        // Treat its scene-local stats as belonging to the previous run until
        // the replacement scene publishes a new RunStatsManager instance.
        lastCommittedStatsId = RunStatsManager.Instance != null
            ? RunStatsManager.Instance.GetInstanceID() : 0;
        runEnded = false;
        lastRunSummary = null;
        FinalEventCompleted = false;
        Expedition = !SuppressPersistentProgress && CurrentDepthId == DepthCatalog.SurfaceId &&
            !string.IsNullOrEmpty(CurrentConfig.SectorId)
            ? new ExpeditionTaskRun(CurrentConfig, CurrencyManager.Instance, MetaProgressionManager.Instance?.SurfaceMap)
            : null;

        upgradesAppliedToCurrentScene = false;
        CreateStartingSector();
        CurrentRewardChanged?.Invoke();

        Debug.Log(
            $"[RunState] New run: " +
            $"character={GetName(character)}, " +
            $"weapon={GetName(weapon)}, " +
            $"stabilizer={GetName(anomalyStabilizer)}"
        );
    }

    private void ApplyPendingSlotBonus()
    {
        var bonus = OrbitalSlotMachine.Pending;
        if (bonus == OrbitalSlotSymbol.None) return;
        if (OrbitalStationState.Telekinetic?.HasPermanentField == true)
        {
            if (bonus == OrbitalSlotSymbol.Expansion)
            {
                OrbitalSlotMachine.TryRedeemLegacyExpansion(CurrencyManager.Instance);
                return;
            }
            if (OrbitalSlotMachine.IsWaitingForWeaponUnlock(bonus)) return;
        }
        if (!UpgradeManager.TryGrantPendingCasinoBonus(OrbitalStationState, bonus, out var candidate))
        {
            Debug.LogError($"[OrbitalSlot] Cannot apply {bonus}; pending bonus retained.", this);
            return;
        }
        OrbitalStationState = candidate;
        // Consume once, only after the run owns a validated grid and reserve.
        OrbitalSlotMachine.ClearPending();
    }


    public void SavePlayerState(GameObject player)
    {
        upgradesAppliedToCurrentScene = false;
        if (player == null)
        {
            Debug.LogWarning("[RunState] Save skipped: player is null.");
            return;
        }

        PlayerHealth health = player.GetComponent<PlayerHealth>();

        if (health == null)
        {
            Debug.LogWarning("[RunState] Save skipped: PlayerHealth not found.");
            return;
        }

        savedCurrentHealth = health.CurrentHealth;
        savedMaxHealth = health.MaxHealth;
        hasHealthSnapshot = true;

        Debug.Log($"[RunState] Saved player health: {savedCurrentHealth}/{savedMaxHealth}");
    }

    public void ApplyToSpawnedPlayer(GameObject player, UpgradeApplier upgradeApplier)
    {
        if (player == null)
            return;

        if (!anomalyInventory.IsEmpty)
            AnomalyPowerRuntime.EnsurePower(player, anomalyInventory.CurrentItem.PowerType, anomalyInventory.Level);

        if (!upgradesAppliedToCurrentScene)
        {
            if (upgradeApplier != null)
            {
                Dictionary<UpgradeData, int> restoredLevels = new();
                foreach (UpgradeData upgrade in pickedUpgrades)
                {
                    restoredLevels.TryGetValue(upgrade, out int level);
                    level++;
                    restoredLevels[upgrade] = level;
                    upgradeApplier.Apply(upgrade, level);
                }
            }
            else if (pickedUpgrades.Count > 0)
            {
                Debug.LogWarning("[RunState] UpgradeApplier not assigned. Upgrades were not restored.");
            }

            upgradesAppliedToCurrentScene = true;
        }

        if (hasHealthSnapshot)
        {
            PlayerHealth health = player.GetComponent<PlayerHealth>();

            if (health != null)
                health.SetRuntimeHealth(savedMaxHealth, savedCurrentHealth);
        }

        Debug.Log($"[RunState] Applied to spawned player. Upgrades: {pickedUpgrades.Count}, hasHealth: {hasHealthSnapshot}");
    }

    private void ClearHealthSnapshot()
    {
        hasHealthSnapshot = false;
        savedCurrentHealth = 0f;
        savedMaxHealth = 0f;
    }

    private string GetName(Object obj)
    {
        return obj != null ? obj.name : "NULL";
    }

    public void SaveExperienceState()
    {
        ExperienceManager experience = ExperienceManager.Instance;

        if (experience == null)
        {
            Debug.LogWarning("[RunState] XP save skipped: ExperienceManager not found.");
            return;
        }

        savedXpLevel = experience.CurrentLevel;
        savedCurrentExp = experience.CurrentExp;
        hasExperienceSnapshot = true;

        Debug.Log($"[RunState] Saved XP: level={savedXpLevel}, exp={savedCurrentExp}");
    }

    public void ApplyToExperienceManager(ExperienceManager experience)
    {
        if (experience == null)
            return;

        int xpGainLevel = itemSlots.GetLevel(UpgradeType.XpGainPercent);
        experience.SetRunUpgradeXpGainMultiplier(
            xpGainLevel > 0
                ? ProductionUpgradeProfiles.XpGainMultiplier(xpGainLevel)
                : 1f);

        if (!hasExperienceSnapshot)
            return;

        experience.RestoreRuntimeExperience(savedXpLevel, savedCurrentExp);

        Debug.Log($"[RunState] Applied XP: level={savedXpLevel}, exp={savedCurrentExp}");
    }

    private void ClearExperienceSnapshot()
    {
        hasExperienceSnapshot = false;
        savedXpLevel = 1;
        savedCurrentExp = 0;
    }
    public void RegisterUpgrade(UpgradeData upgrade)
    {
        if (upgrade == null)
            return;

        pickedUpgrades.Add(upgrade);

        Debug.Log($"[RunState] Registered upgrade: {upgrade.upgradeName}. Total: {pickedUpgrades.Count}");
    }

    public void AdvanceThreat(float deltaTime, float valuePerSecond)
    {
        if (runEnded || deltaTime <= 0f)
            return;

        threatElapsedTime += deltaTime;
        threatValue = Mathf.Clamp(
            threatValue + deltaTime * Mathf.Max(0f, valuePerSecond),
            0f,
            100f
        );
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public void SetSelectedWeaponForDebug(WeaponData weapon)
    {
        if (!runEnded && weapon != null)
            SelectedWeapon = weapon;
    }

    public bool TrySetUpgradeLevelForDebug(
        UpgradeData upgrade,
        int targetLevel,
        UpgradeApplier upgradeApplier)
    {
        if (runEnded || upgrade == null || upgradeApplier == null ||
            !itemSlots.TrySetLevelForDebug(upgrade, targetLevel))
        {
            return false;
        }

        pickedUpgrades.RemoveAll(item => item == upgrade);
        for (int i = 0; i < targetLevel; i++)
            pickedUpgrades.Add(upgrade);

        upgradeApplier.ApplyDebugProductionBuild(itemSlots);
        return true;
    }

    public void ClearUpgradesForDebug(UpgradeApplier upgradeApplier)
    {
        pickedUpgrades.Clear();
        itemSlots.Clear();
        upgradeApplier?.ApplyDebugProductionBuild(itemSlots);
    }

    public void SetThreatForDebug(float value)
    {
        if (runEnded)
            return;

        threatValue = Mathf.Clamp(value, 0f, 100f);
    }
#endif

    internal AnomalyGrantResult TryGrantAnomalyItem(AnomalyItemData item)
    {
        AnomalyGrantResult result = runEnded
            ? AnomalyGrantResult.Invalid
            : anomalyInventory.TryGrant(item);

        Debug.Log(
            $"[RunState] Anomaly grant '{(item != null ? item.Id : "NULL")}' " +
            $"=> {result}. Level: {anomalyInventory.Level}."
        );

        if (result == AnomalyGrantResult.Accepted ||
            result == AnomalyGrantResult.Upgraded)
        {
            AnomalyPowerRuntime.EnsurePower(
                PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true)?.gameObject,
                anomalyInventory.CurrentItem.PowerType,
                anomalyInventory.Level);
        }

        return result;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public AnomalyGrantResult DebugTryGrantAnomalyItem(AnomalyItemData item) => TryGrantAnomalyItem(item);

    public void DebugClearAnomalyItem()
    {
        if (runEnded || anomalyInventory.IsEmpty)
            return;

        AnomalyPowerRuntime.DeactivatePower(
            PlayerRuntimeReference.ResolvePlayerTransform(forceLookup: true)?.gameObject,
            anomalyInventory.CurrentItem.PowerType);
        anomalyInventory.Clear();
    }

#endif

    [ContextMenu("Debug/Clear Item Slots")]
    private void DebugClearItemSlots()
    {
        itemSlots.Clear();
    }

    [ContextMenu("Debug/Log Item Slots")]
    private void DebugLogItemSlots()
    {
        IReadOnlyList<RunItemSlot> slots = itemSlots.Slots;

        for (int i = 0; i < slots.Count; i++)
        {
            RunItemSlot slot = slots[i];
            string itemName = slot.Item != null ? slot.Item.upgradeName : "Empty";
            Debug.Log($"[RunState] Item slot {i}: {itemName}, level {slot.Level}", this);
        }
    }

    public void RegisterCompletedLevel(TelekineticItem rewardTarget = null)
    {
        if (runEnded)
            return;

        if (CurrentSector == null)
        {
            Debug.LogError(
                "[RunState] Cannot register sector completion: " +
                "CurrentSector is missing."
            );
            return;
        }

        int sectorNumber = CurrentSector.SectorNumber;
        if (sectorNumber == RunRoute.TutorialSector) return;

        if (lastCompletedSectorNumber == sectorNumber)
        {
            Debug.LogWarning(
                $"[RunState] Sector {sectorNumber} completion was already registered."
            );
            return;
        }

        completedLevels++;
        // Preserve the completion gold budget per minute as the HUD counts each battle.
        completedLevelRewardMultiplierTotal +=
            CurrentSector.CompletionGoldMultiplier * (CurrentSector.Duration / 180f);
        lastCompletedSectorNumber = sectorNumber;
        // Directed station sector parts are committed through the shared reward flow.
        if (CurrentSector.RouteNode is { } node && OrbitalStationState?.Telekinetic?.HasPermanentField != true)
            OrbitalStationState?.AwardRouteLevel(node.RewardProfile == RewardProfile.WeaponLevel, rewardTarget);
        RefreshExpeditionProgress();
        CurrentRewardChanged?.Invoke();

        Debug.Log(
            $"[RunState] Completed sector {sectorNumber}. " +
            $"Completed levels: {completedLevels}, " +
            $"reward total x{completedLevelRewardMultiplierTotal:F2}"
        );
    }

    public void CommitCurrentSceneStats()
    {
        if (runEnded)
            return;

        RunStatsManager stats = RunStatsManager.Instance;

        if (stats == null)
        {
            Debug.LogWarning(
                "[RunState] RunStatsManager is missing. " +
                "Current scene stats were not committed."
            );

            return;
        }

        if (lastCommittedStatsId == stats.GetInstanceID())
        {
            Debug.Log(
                "[RunState] Current scene stats were already committed."
            );

            return;
        }

        accumulatedKills += stats.Kills;
        accumulatedKillRewardUnits += stats.KillRewardUnits;
        accumulatedRunTime += stats.RunTime;
        lastCommittedStatsId = stats.GetInstanceID();
        CurrentRewardChanged?.Invoke();

        Debug.Log(
            $"[RunState] Scene stats committed. " +
            $"Total kills={accumulatedKills}, " +
            $"time={accumulatedRunTime:F1}, " +
            $"levels={completedLevels}"
        );
    }

    // Presentation snapshot only: no commit, payout, consumption or state reset.
    public RunSummary GetRunSummarySnapshot(RunEndReason reason)
    {
        if (runEnded)
            return lastRunSummary;
        var summary = PopulateSummaryDetails(new RunSummary(reason, completedLevels,
            GetCurrentRunKills(), IsTrialRun ? Trial.Elapsed : GetCurrentRunTime(), GetCurrentGoldReward(reason)));
        if (IsTrialRun) { summary.IsTrial = true; summary.TrialBestSeconds = TrialProgression.BestSeconds; }
        return summary;
    }

    private float enemyDamage;
    internal void RecordEnemyDamage(float amount)
    {
        if (!runEnded && !IsTrialRun && CurrentSector != null && !lifecycleBusy) enemyDamage += amount;
    }

    private RunSummary PopulateSummaryDetails(RunSummary summary)
    {
        summary.EnemyDamage = enemyDamage;
        summary.SectorNumber = CurrentSector?.SectorNumber ?? CurrentLevel;
        summary.PlayerLevel = ExperienceManager.Instance != null
            ? ExperienceManager.Instance.currentLevel : savedXpLevel;
        if (OrbitalStationState?.Telekinetic is { } build)
        {
            if (summary.EndReason == RunEndReason.Victory)
            {
                summary.Parts = new TelekineticPart[build.Items.Count];
                summary.Grades = new int[build.Items.Count];
                for (int i = 0; i < build.Items.Count; i++)
                {
                    summary.Parts[i] = build.Items[i].Kind;
                    summary.Grades[i] = build.Items[i].Level;
                }
            }
            summary.GridSize = build.AvailableRadius * 2 + 1;
            if (build.HasPermanentField)
                summary.GridUnlockedCells = PermanentGridProgression.UnlockedCount(build.PermanentField);
            foreach (var item in build.Items)
            {
                if (item.IsWeapon) summary.InstalledWeapons++;
                else if (item.IsModule || item.Kind == TelekineticPart.Energy) summary.OrbitalModuleCount++;
            }
        }
        else if (OrbitalStationState != null)
        {
            summary.OrbitalRingCount = OrbitalStationState.UsesSegmentedOrbit
                ? OrbitalStationState.UnlockedSegmentedLevels : OrbitalStationState.Rings.Count;
            summary.OrbitalModuleCount = OrbitalStationState.Modules.Count;
        }
        summary.Cores = Expedition?.Snapshot;
        return summary;
    }

    public RunSummary EndRun(RunEndReason reason) => EndRun(reason, RunId);

    public RunSummary EndRun(RunEndReason reason, int expectedRunId)
    {
        if (expectedRunId != RunId) return null;
        if (runEnded || lifecycleBusy)
            return lastRunSummary;

        lifecycleBusy = true;
        try
        {
            if (IsFiringRange)
            {
                lastRunSummary = null;
                return null; // Only the finally block runs. No records, gold, missions or summary.
            }
            CommitCurrentSceneStats();
            if (IsTrialRun)
            {
                // The authoritative timer latches completion. A premature completion
                // request cannot turn an aborted simulation into a record.
                var result = Trial.Result ?? Trial.Finish(reason == RunEndReason.PlayerDied
                    ? TrialEndReason.Died : TrialEndReason.Cancelled);
                var trialReason = result.Reason == TrialEndReason.Completed ? RunEndReason.TrialCompleted :
                    result.Reason == TrialEndReason.Died ? RunEndReason.PlayerDied : RunEndReason.ReturnedToBunker;
                lastRunSummary = PopulateSummaryDetails(new RunSummary(trialReason, 0, accumulatedKills, result.SurvivedSeconds, 0));
                lastRunSummary.IsTrial = true;
                lastRunSummary.TrialBestSeconds = TrialProgression.BestSeconds;
                runEnded = true;
                if (!developmentRun && TrialProgression.TrySettle(result, CurrencyManager.Instance, out var settled))
                {
                    lastRunSummary.GoldEarned = settled.Gold;
                    lastRunSummary.TrialBestSeconds = settled.BestSeconds;
                    lastRunSummary.TrialNewRecord = settled.NewRecord;
                }
                return lastRunSummary;
            }
            bool confirmedVictory = reason == RunEndReason.Victory &&
                CurrentSector != null && RunRoute.IsFinalSector(CurrentSector.SectorNumber) &&
                RunFlowController.Instance != null && RunFlowController.Instance.IsVictoryConfirmed && FinalObjectiveSatisfied;
            // The final sector and its chosen route reward are committed at the exit, before the boss.
            if (!IsTrainingRun) Expedition?.Finish(reason, confirmedVictory && !developmentRun);
            lastRunSummary = PopulateSummaryDetails(new RunSummary(reason, completedLevels,
                accumulatedKills, accumulatedRunTime, GetCurrentGoldReward(reason)));

            // Latch before meta notifications: reentrant end/begin cannot pay
            // twice or replace the state while this boundary still owns it.
            runEnded = true;
            if (!SuppressPersistentProgress)
            {
                CurrencyManager.Instance?.AddGold(lastRunSummary.GoldEarned);
                if (confirmedVictory)
                {
                    MetaProgressionManager.EnsureExists().AcquireGuardianAccess();
                    lastRunSummary.EscapeProtocolCompleted = MetaProgressionManager.Instance.TryCompleteEscapeProtocol(CurrentConfig, reason, true);
                    UnlockProgressService.Instance?.AddProgressByCondition(
                        UnlockConditionType.CompleteRun, string.Empty, 1);
                }
            }
            if (!IsTrainingRun) RunFinished?.Invoke(CurrentConfig, reason, confirmedVictory && !developmentRun);
        }
        finally
        {
            runEnded = true;
            ReleaseSceneRuntime();
            ClearFinishedRunCompatibilityState();
            lifecycleBusy = false;
        }
        return lastRunSummary;
    }

    public bool RestartRun(RunEndReason reason, int expectedRunId)
    {
        if (!IsActiveRun(expectedRunId) || !CanRetryCurrentRun) return false;
        var character = SelectedCharacter;
        var stage = startingStageProfile;
        var rule = startingWorldRule;
        var anomaly = startingLocalAnomaly;
        var stabilizer = CurrentAnomalyStabilizer;
        int depth = CurrentDepthId;
        bool dev = developmentRun;
        bool trial = IsTrialRun;
        bool training = IsTrainingRun;
        var config = CurrentConfig;
        var graph = entryGraph;
        var entry = entryNode;
        EndRun(reason, expectedRunId);
        if (trial && !dev) BeginTrialRun(character, stage, rule, anomaly);
        else if (training) BeginTrainingRun(character, stage, rule, anomaly);
        else BeginNewRun(character, null, stage, rule, anomaly, stabilizer, depth, dev, config, graph, entry);
        return true;
    }

    public bool TryConsumeLastRunSummary(out RunSummary summary)
    {
        if (lifecycleBusy) { summary = null; return false; }
        summary = lastRunSummary;

        if (summary == null)
            return false;

        lastRunSummary = null;
        return true;
    }

    public void BeginNewRun(
        CharacterData character,
        WeaponData weapon,
        StageProfileData stageProfile,
        WorldRuleData worldRule,
        LocalAnomalyData localAnomaly,
        bool isDevelopmentRun = false)
    {
        if (lifecycleBusy) return;
        if (isDevelopmentRun) developmentRun = true;
        if (!runEnded) EndRun(RunEndReason.ReturnedToBunker, RunId);
        CurrentConfig = RunConfig.Default;
        CurrentDepthId = DepthCatalog.SurfaceId;
        startingStageProfile = stageProfile;
        startingWorldRule = worldRule;
        startingLocalAnomaly = localAnomaly;
        BeginNewRunInternal(character, weapon, null, isDevelopmentRun);
    }

    public void BeginNewRun(
        CharacterData character,
        WeaponData weapon,
        StageProfileData stageProfile,
        WorldRuleData worldRule,
        LocalAnomalyData localAnomaly,
        AnomalyStabilizerData anomalyStabilizer,
        int depthId = DepthCatalog.SurfaceId,
        bool isDevelopmentRun = false,
        RunConfig config = null, RunRouteGraph graph = null, RouteNode entry = null)
    {
        if (lifecycleBusy) return;
        if (isDevelopmentRun) developmentRun = true;
        if (!runEnded) EndRun(RunEndReason.ReturnedToBunker, RunId);
        CurrentConfig = (config ?? RunConfig.Default).ValidateContentAvailability();
        CurrentDepthId = depthId;
        startingStageProfile = stageProfile;
        startingWorldRule = worldRule;
        startingLocalAnomaly = localAnomaly;
        BeginNewRunInternal(character, weapon, anomalyStabilizer, isDevelopmentRun, graph, entry);
    }

    private void CreateStartingSector()
    {
        if (startingStageProfile == null ||
            startingWorldRule == null ||
            startingLocalAnomaly == null)
        {
            Debug.LogError(
                "[RunState] Starting sector configuration is missing. " +
                "CurrentSector was not created."
            );
            return;
        }

        if (startingStageProfile.SectorNumber != 1)
        {
            Debug.LogError(
                $"[RunState] Starting StageProfile " +
                $"'{startingStageProfile.name}' is not sector 1."
            );
            return;
        }

        SetCurrentSector(IsTrainingRun
            ? new RunSector(RunRoute.TutorialSector, startingStageProfile, startingWorldRule, startingLocalAnomaly)
            : CreateFirstNormalSector());
    }

    public RunSector CreateFirstNormalSector() => new RunSector(
        RunRoute.FirstSector, startingStageProfile, startingWorldRule, startingLocalAnomaly, entryNode);

    public void ClearFinishedRunCompatibilityState()
    {
        if (!runEnded)
            return;

        ClearCurrentSector();
        SelectedCharacter = null;
        SelectedWeapon = null;
        pickedUpgrades.Clear();
        itemSlots.Clear();
        ClearExperienceSnapshot();
        ClearHealthSnapshot();
        upgradesAppliedToCurrentScene = false;
        enemyDamage = 0;
        accumulatedKills = 0;
        accumulatedKillRewardUnits = 0f;
        accumulatedRunTime = 0f;
        completedLevels = 0;
        completedLevelRewardMultiplierTotal = 0f;
        lastCompletedSectorNumber = 0;
        ExchangeSector = 0;
        ExchangeUsed = false;
        productionRewardChestSectorNumber = 0;
        productionRewardChestSpawned = false;
        lastCommittedStatsId = 0;
        CurrentAnomalyStabilizer = null;
        AnomalyModifiers = AnomalyRunModifiers.None;
        anomalyInventory.Clear();
        OrbitalStationState = null;
        CurrentConfig = RunConfig.Default;
        Expedition = null;
        Trial = null;
        IsTrainingRun = false;
        IsFiringRange = false;
        LocalTrialRuntimeRoot = null;
        startingStageProfile = null;
        startingWorldRule = null;
        startingLocalAnomaly = null;
        CurrentDepthId = DepthCatalog.SurfaceId;
    }
}
