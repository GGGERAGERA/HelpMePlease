using System.Collections;
using UnityEngine;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;

public enum RunPhase { NormalSector, WaitingForRewards, FinalBossIntro, FinalBossCombat, Victory, Stopped }

public sealed class RunFlowController : MonoBehaviour
{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public static event System.Action DebugVictoryConfirmed;
#endif
    [SerializeField] private TutorialOverlayPresenter tutorialPresentation;
    public TutorialOverlayPresenter TutorialPresentation => tutorialPresentation;
    public static RunFlowController Instance { get; private set; }
    public event System.Action ExitUnlocked;
    public event System.Action ExitReached;

    [Header("Level Choice")]
    [SerializeField] private LevelChoiceManager levelChoiceManager;
    internal LevelChoiceManager LevelChoice => levelChoiceManager;
    internal OrbitalRelayEvent ActiveRelay => worldEventSpawner != null ? worldEventSpawner.ActiveEvent as OrbitalRelayEvent : null;

    [Header("Level Mechanics")]
    [SerializeField] private WorldEventSpawner worldEventSpawner;
    [SerializeField] private NoDamageChallenge noDamageChallenge;

    [Header("Final Boss Phase")]
    [SerializeField] private RunBossSpawner bossSpawner;
    [SerializeField] private CharacterSpawner characterSpawner;
    [SerializeField] private WorldHazardDirector worldHazardDirector;

    private EnemySpawner enemySpawner;
    private EnemyHealth finalBoss;
    private bool levelCompleted;
    private StageProfileData sectorProfile;
    private float sectorDuration;
    private int runId;
    private System.Action<int> trialWaveChanged;
    private int appliedTrialWave = -1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal void DebugBindRun(int id) => runId = id;
#endif
    private bool openingWeaponPending, openingModulePending;
    public float SectorElapsedTime { get; private set; }
    public bool IsExitUnlocked { get; private set; }
    public float ExitMinimumTimeRemaining => !TutorialController.IsTutorialSector && sectorProfile != null
        ? Mathf.Max(0f, sectorDuration - SectorElapsedTime) : 0f;
    public bool IsExitRecovering => enemySpawner != null && enemySpawner.IsRecoveringFromFirstAutomaticAssault;
    private bool CanUnlockExit => RunStateManager.Instance?.IsTrialRun != true && (TutorialController.IsTutorialSector
        ? TutorialController.IsActive && TutorialController.Active.GoalCompleted
        : sectorProfile != null && SectorElapsedTime >= sectorDuration &&
            (!RunRoute.IsFinalSector(RunStateManager.Instance.CurrentSector.SectorNumber) ||
                RunStateManager.Instance.FinalObjectiveSatisfied));
    public RunPhase Phase { get; private set; } = RunPhase.Stopped;
    public EnemyHealth FinalBoss => finalBoss;
    public bool IsVictoryConfirmed => Phase == RunPhase.Victory;

    public void BindEnemySpawner(EnemySpawner spawner) => enemySpawner = spawner;

    public void InitializeSector(StageProfileData profile) => InitializeSector(profile, true);

    internal void InitializeSector(StageProfileData profile, bool includeWorldHazards)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugResetFilmingBoss();
#endif
        trialWaveChanged = null;
        appliedTrialWave = -1;
        runId = RunStateManager.Instance.RunId;
        Phase = RunPhase.NormalSector;
        levelCompleted = false;
        finalBoss = null;
        sectorProfile = profile;
        var run = RunStateManager.Instance;
        openingWeaponPending = openingModulePending = !run.IsDevelopmentRun && !run.IsTrialRun &&
            run.CurrentSector.SectorNumber == RunRoute.FirstSector && run.CurrentSector.RouteNode?.Difficulty == RouteDifficulty.Easy;
        sectorDuration = run.CurrentSector.Duration;
        SectorElapsedTime = 0f;
        IsExitUnlocked = false;
        TutorialController.Prepare(this);
        worldHazardDirector?.Initialize(includeWorldHazards && profile != null ? profile.WorldHazards : null,
            this, characterSpawner, GameplayAreaService.Instance);
    }

    public void InitializeTrial(StageProfileData profile, System.Action<int> waveChanged, bool includeWorldHazards = true)
    {
        InitializeSector(profile, includeWorldHazards);
        sectorDuration = TrialSession.Duration;
        trialWaveChanged = waveChanged;
        ApplyTrialWave(0);
    }

    private void ApplyTrialWave(int wave)
    {
        if (appliedTrialWave == wave) return;
        appliedTrialWave = wave;
        trialWaveChanged?.Invoke(wave);
    }

    private void Update()
    {
        if (Phase != RunPhase.NormalSector || levelCompleted) return;
        var trial = RunStateManager.Instance?.Trial;
        if (trial == null)
        {
            UpdateSectorClock(SectorElapsedTime + Time.deltaTime);
            if (!IsExitUnlocked && Time.deltaTime > 0 && (openingWeaponPending || openingModulePending))
                TryOpeningReward();
            return;
        }
        if (trialWaveChanged == null || !CanContinue || SceneTransitionOverlay.IsTransitioning) return;
        trial.Advance(Time.deltaTime);
        SectorElapsedTime = trial.Elapsed;
        if (trial.Result.HasValue)
        {
            if (trial.Result.Value.Reason == TrialEndReason.Completed)
                RunEndService.Instance?.CompleteTrial();
            return;
        }
        ApplyTrialWave(trial.Wave);
    }

    // GDD 7.4. Fill gaps in the first easy sector without duplicating drops or queuing two pauses.
    private void TryOpeningReward()
    {
        if (SectorElapsedTime < (openingWeaponPending ? 10f : 22f)) return;
        if (SceneTransitionOverlay.IsTransitioning || !CanContinue || !RewardsResolved) return;
        var rewards = UpgradeManager.Instance;
        if (rewards == null || !rewards.CanAcceptWorldEventReward) return;
        // A recent XP card can otherwise be followed immediately by the scripted offer.
        // Leave the last second of either window free to deliver a still-missing part.
        if (rewards.WithinChoiceGap && (openingWeaponPending ? SectorElapsedTime < 19f : ExitMinimumTimeRemaining > 1f))
            return;
        var build = RunStateManager.Instance.OrbitalStationState?.Telekinetic;
        if (build == null || !build.HasPermanentField) return;

        if (openingWeaponPending)
        {
            openingWeaponPending = SectorElapsedTime < 20f && !rewards.TryOpeningPart(build, true);
            return;
        }
        openingModulePending = !rewards.TryOpeningPart(build, false);
    }

    private void UpdateSectorClock(float elapsedTime)
    {
        SectorElapsedTime = elapsedTime;
        if (!IsExitUnlocked && CanUnlockExit)
        {
            IsExitUnlocked = true;
            if (!TutorialController.IsTutorialSector)
                RunMessageService.Instance?.ShowCustom("hud.exit.opened", string.Empty, 2f);
            ExitUnlocked?.Invoke();
        }
    }

    private bool CanContinue => isActiveAndEnabled &&
        Phase != RunPhase.Stopped && Phase != RunPhase.Victory &&
        RunStateManager.Instance != null && RunStateManager.Instance.IsActiveRun(runId) &&
        characterSpawner != null && characterSpawner.SpawnedPlayer != null &&
        !characterSpawner.SpawnedPlayer.GetComponent<PlayerHealth>().IsDead &&
        characterSpawner.SpawnedPlayer.GetComponentInChildren<OrbitalStationRuntime>() is { IsInitialized: true };

    private bool RewardsResolved =>
        (UpgradeManager.Instance == null || (UpgradeManager.Instance.IsRewardQueueIdle && !UpgradeManager.Instance.HasEarnedLevels)) &&
        characterSpawner.SpawnedPlayer.GetComponentInChildren<OrbitalStationRuntime>().InputOwner.CanTransition;

    public void StopRunGameplay()
    {
        EndSectorActivities();
        AudioService.Instance?.StopAllManagedLoops();
        StopAllCoroutines();
        if (Phase != RunPhase.Victory) Phase = RunPhase.Stopped;
        enemySpawner?.StopSpawning();
    }

    private void EndSectorActivities() => worldHazardDirector?.Cancel();

    private void OnEnable() => RunStateManager.EnsureExists().RegisterSceneCleanup(ReleaseRunScene);
    private void OnDisable()
    {
        RunStateManager.Instance?.UnregisterSceneCleanup(ReleaseRunScene);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugResetFilmingBoss();
#endif
        StopRunGameplay();
    }

    private void ReleaseRunScene()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugResetFilmingBoss();
#endif
        StopRunGameplay();
        Phase = RunPhase.Stopped;
        finalBoss = null;
        sectorProfile = null;
        trialWaveChanged = null;
        appliedTrialWave = -1;
        SectorElapsedTime = 0f;
        IsExitUnlocked = false;
        noDamageChallenge?.CancelChallenge();
    }

    public bool IsLevelCompleted => levelCompleted;
    internal bool GuardianRespite => Phase is RunPhase.FinalBossIntro or RunPhase.Victory ||
        (Phase == RunPhase.WaitingForRewards && levelCompleted &&
         RunStateManager.Instance?.CurrentSector?.SectorNumber == RunRoute.FinalSector);

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private const float VictoryHoldSeconds = .85f;

    internal void HandleBossSecondPhase(EnemyHealth boss)
    {
        if (Phase == RunPhase.FinalBossCombat && boss != null && boss == finalBoss && !boss.IsDead)
            RunMessageService.Instance?.ShowCustom("guardian.phase", "guardian.predict", 2f);
    }

    public void HandleBossDefeated(EnemyHealth boss)
    {
        if (!CanContinue || Phase != RunPhase.FinalBossCombat ||
            boss == null || boss != finalBoss || !boss.IsDead)
            return;

        Phase = RunPhase.Victory;
        RunMessageService.Instance?.ShowOutcome("guardian.defeated", VictoryHoldSeconds);
        if (boss.TryGetComponent<BossRocketAttack>(out var rockets))
        {
            CameraShake.Instance?.Shake(.38f, .22f);
            AudioService.Instance?.PlayAt(AudioCueId.Explosion, boss.transform.position);
            rockets.PlayDefeat();
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugVictoryConfirmed?.Invoke();
#endif
        StopRunGameplay();
        // Let EnemyHealth finish its death/loot callbacks before unloading the scene.
        StartCoroutine(CompleteVictory());
    }

    private IEnumerator CompleteVictory()
    {
        yield return new WaitForSecondsRealtime(VictoryHoldSeconds);
        if (RunStateManager.Instance != null && RunStateManager.Instance.IsActiveRun(runId))
            RunEndService.Instance?.CompleteRunVictory();
    }

    public bool HandleExitReached()
    {
        if (RunStateManager.Instance?.IsTrialRun == true || levelCompleted || Phase != RunPhase.NormalSector || !IsExitUnlocked || !CanContinue)
            return false;

        RunStateManager runState = RunStateManager.Instance;
        int sectorNumber = runState != null && runState.CurrentSector != null
            ? runState.CurrentSector.SectorNumber
            : 0;

        if (sectorNumber == RunRoute.TutorialSector)
        {
            if (!RewardsResolved || !TutorialController.IsActive ||
                TutorialController.Active.Step != TutorialStep.Exit ||
                RunEndService.Instance == null) return false;
            levelCompleted = true;
            Phase = RunPhase.WaitingForRewards;
            enemySpawner?.StopSpawning();
            ExitReached?.Invoke();
            StartCoroutine(CompleteTutorial());
            return true;
        }

        if (!RunRoute.IsExplorationSector(sectorNumber))
        {
            Debug.LogWarning(
                $"[RunFlowController] Exit ignored in sector {sectorNumber}."
            );
            return false;
        }

        bool finalSector = RunRoute.IsFinalSector(sectorNumber);
        if (finalSector)
        {
            if (!runState.FinalObjectiveSatisfied) return false;
            if (bossSpawner == null || enemySpawner == null ||
                RunEndService.Instance == null || !bossSpawner.CanSpawn(runState.CurrentSector))
            {
                Debug.LogError("[RunFlowController] Final boss phase dependencies are missing.", this);
                return false;
            }
        }
        else if (levelChoiceManager == null || !levelChoiceManager.CanLeaveTutorial)
        {
            Debug.LogError("[RunFlowController] Next sector transition is unavailable.", this);
            return false;
        }

        levelCompleted = true;
        Phase = RunPhase.WaitingForRewards;
        worldEventSpawner?.CancelActiveEventsForDeparture();
        enemySpawner?.StopSpawning();
        EndSectorActivities();
        ExitReached?.Invoke();
        StartCoroutine(CompleteSector(runState, finalSector));
        return true;
    }

    private IEnumerator CompleteSector(RunStateManager run, bool finalSector)
    {
        // A gameplay departure can resolve an active event and enqueue its earned reward.
        yield return null;
        while (CanContinue && !RewardsResolved) yield return null;
        if (!CanContinue) yield break;

        TelekineticItem rewardTarget = null;
        if (run.CurrentSector.RouteNode is { } node && run.OrbitalStationState?.Telekinetic is { } build)
        {
            var rewards = UpgradeManager.Instance;
            if (rewards == null || !rewards.TryShowRouteReward(build, node.RewardProfile, item => rewardTarget = item))
            {
                Debug.LogError("[RunFlowController] Sector reward presentation is unavailable.", this);
                levelCompleted = false;
                Phase = RunPhase.NormalSector;
                enemySpawner?.ResumeSpawning();
                yield break;
            }
            while (CanContinue && !RewardsResolved) yield return null;
            if (!CanContinue) yield break;
        }

        RegisterCurrentLevelCompletion();
        run.RegisterCompletedLevel(rewardTarget);
        if (finalSector)
        {
            worldEventSpawner?.CloseForFinalBoss();
            yield return FinalBossRoutine();
        }
        else if (!levelChoiceManager.TryShowChoices())
            Debug.LogError("[RunFlowController] Could not show the next route choices.", this);
    }

    public void ApplyLevelMechanics()
    {

        worldEventSpawner?.SetHoldPointEnabled(false);
        noDamageChallenge?.CancelChallenge();
    }

    private IEnumerator CompleteTutorial()
    {
        yield return null;
        while (CanContinue && !RewardsResolved) yield return null;
        if (CanContinue) RunEndService.Instance.ReturnToBunker();
    }
    private IEnumerator FinalBossRoutine(bool skipPreparation = false)
    {
        // Defer to the next frame so all callbacks from entering the zone finish
        // enqueueing rewards. Polling owns no callbacks in the reward manager.
        yield return null;
        while (CanContinue && !RewardsResolved) yield return null;
        if (!CanContinue) { StopRunGameplay(); yield break; }

        Phase = RunPhase.FinalBossIntro;
        enemySpawner?.PrewarmFeedback(RunStateManager.Instance.CurrentSector.BossPrefab);
        RunMessageService.Instance?.Show(RunMessageType.BossIncoming);
        AudioService.Instance?.Play(AudioCueId.BossSpawn);
        CameraShake.Instance?.Shake(2f, 0.05f);

        float remaining = skipPreparation ? 0f : sectorProfile.BossPreparationDuration;
        while (CanContinue && (remaining > 0f || !RewardsResolved))
        {
            if (RewardsResolved) remaining -= Time.deltaTime;
            yield return null;
        }

        while (CanContinue)
        {
            if (RewardsResolved && bossSpawner.TrySpawn(
                RunStateManager.Instance.CurrentSector,
                characterSpawner.SpawnedPlayer.transform, out finalBoss))
            {
                enemySpawner?.ConfigureEnemyFeedbackPools(finalBoss);
                Phase = RunPhase.FinalBossCombat;
                RunMessageService.Instance?.ShowCustom("guardian.engage", "guardian.evade", 1.8f);
                yield break;
            }
            // A temporarily blocked spawn area must not permanently lock the run.
            yield return new WaitForSeconds(0.5f);
        }
        StopRunGameplay();
    }

    private void RegisterCurrentLevelCompletion()
    {
        RunStateManager runState = RunStateManager.Instance;

        if (runState == null || runState.CurrentSector == null)
        {
            Debug.LogError(
                "[RunFlowController] CurrentSector is missing. " +
                "World Rule completion was not registered."
            );

            return;
        }

        WorldRuleData completedRule = runState.CurrentSector.WorldRule;
        if (runState.SuppressPersistentProgress) return;

        if (completedRule == null)
        {
            Debug.Log(
                "[RunFlowController] No WorldRule unlock progress to register."
            );

            return;
        }

        if (UnlockProgressService.Instance == null)
        {
            Debug.LogWarning(
                "[RunFlowController] UnlockProgressService is missing."
            );

            return;
        }

        string modifierId = GetModifierUnlockId(completedRule);

        if (string.IsNullOrWhiteSpace(modifierId))
            return;

        Debug.Log(
            $"[RunFlowController] Register completion: " +
            $"type={UnlockConditionType.CompleteLevelModifier}, " +
            $"targetId='{modifierId}', " +
            $"worldRule='{completedRule.name}'"
        );
        UnlockProgressService.Instance.AddProgressByCondition(
            UnlockConditionType.CompleteLevelModifier,
            modifierId,
            1
        );

        Debug.Log(
            $"[RunFlowController] Completed level modifier: {modifierId}"
        );
    }

    private string GetModifierUnlockId(WorldRuleData rule)
    {
        if (rule != null)
        {
            switch (rule.RuleType)
            {
                case WorldRuleType.Darkness:
                case WorldRuleType.Rain:
                case WorldRuleType.Snow:
                    return rule.Id;

                case WorldRuleType.None:
                case WorldRuleType.Wind:
                case WorldRuleType.Golden:
                case WorldRuleType.Condensation:
                    return string.Empty;
            }
        }

        return string.Empty;
    }



#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private bool filmingBoss;
    private Coroutine filmingBossRoutine;
    public bool IsFilmingBoss => filmingBoss;

    public string FilmingBossUnavailableReason => !CanContinue ? "Нет активного живого игрока" :
        TutorialController.IsTutorialSector ? "Сначала завершите обучение" :
        !RewardsResolved ? "Закройте выбор награды или действие с орбитой" :
        !filmingBoss && (Phase != RunPhase.NormalSector || levelCompleted) ? "Бой или переход уже начат" :
        bossSpawner == null || !bossSpawner.CanSpawn(RunStateManager.Instance.CurrentSector) ? "Босс сектора не настроен" : null;

    public bool DebugStartFilmingBoss()
    {
        if (FilmingBossUnavailableReason != null) return false;
        DebugResetFilmingBoss();
        RunStateManager.Instance.DebugMarkDevelopmentRun();
        enemySpawner?.StopSpawning();
        filmingBoss = true;
        Phase = RunPhase.WaitingForRewards;
        filmingBossRoutine = StartCoroutine(FinalBossRoutine(true));
        return true;
    }

    public void DebugResetFilmingBoss()
    {
        if (!filmingBoss) return;
        if (filmingBossRoutine != null) StopCoroutine(filmingBossRoutine);
        filmingBossRoutine = null;
        if (finalBoss != null)
        {
            finalBoss.gameObject.SetActive(false);
            Destroy(finalBoss.gameObject);
        }
        finalBoss = null;
        filmingBoss = false;
        if (Phase != RunPhase.Victory && Phase != RunPhase.Stopped) Phase = RunPhase.NormalSector;
    }

    public bool CanDebugCompleteCurrentLevel
    {
        get
        {
            var run = RunStateManager.Instance;
            var sector = run?.CurrentSector;
            if (sector == null || !RunRoute.IsExplorationSector(sector.SectorNumber) || sectorProfile == null ||
                levelCompleted || Phase != RunPhase.NormalSector || !CanContinue || !RewardsResolved ||
                SceneTransitionOverlay.IsTransitioning)
                return false;

            if (RunRoute.IsFinalSector(sector.SectorNumber))
                return run.FinalObjectiveSatisfied && bossSpawner != null && bossSpawner.CanSpawn(sector) &&
                    enemySpawner != null && RunEndService.Instance != null;

            return levelChoiceManager != null && !levelChoiceManager.IsChoosing &&
                levelChoiceManager.CanChoose && levelChoiceManager.CanLeaveTutorial;
        }
    }

    public bool TryDebugCompleteCurrentLevel()
    {
        if (!CanDebugCompleteCurrentLevel)
            return false;

        if (SectorElapsedTime < sectorDuration)
            RunStateManager.Instance.DebugMarkDevelopmentRun();
        UpdateSectorClock(sectorDuration);
        return HandleExitReached();
    }
#endif

}
