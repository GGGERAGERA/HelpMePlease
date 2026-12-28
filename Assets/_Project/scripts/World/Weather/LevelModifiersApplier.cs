using System.Collections;
using UnityEngine;

public sealed class LevelModifiersApplier : MonoBehaviour
{
    [Header("Editor Direct Play")]
    [SerializeField] private StageProfileData devStageProfile;
    [SerializeField] private WorldRuleData devWorldRule;
    [SerializeField] private LocalAnomalyData devLocalAnomaly;

    [Header("Enemy Systems")]
    [SerializeField] private EnemySpawner enemySpawner;

    [Header("Run Flow")]
    [SerializeField] private RunFlowController runFlowController;
    [SerializeField] private LevelAnomalyController anomalyController;
    [SerializeField] private WorldRuleController worldRuleController;
    [SerializeField] private ExplorationSectorConfig explorationConfig;

    [SerializeField] private RunThreatController threatController;
    [SerializeField] private GameplayAreaService gameplayArea;
    [SerializeField] private WorldEventSpawner eventSpawner;
    [SerializeField] private ProductionExplorationSectorController exploration;
    private CharacterSpawner characters;
    private BunkerTrialArenaDynamics localTrialArena;
    internal void ConfigureLocalTrialArena(BunkerTrialArenaDynamics arena) => localTrialArena = arena;
    public bool IsInitialized { get; private set; }
    internal bool IsAwaitingFirstRoute { get; private set; }

    public void BindScene(CharacterSpawner playerOwner, EnemySpawner enemies)
    {
        characters = playerOwner;
        enemySpawner = enemies;
        runFlowController.LevelChoice.BindScene(playerOwner);
        eventSpawner.BindScene(enemies, gameplayArea);
        worldRuleController.BindEnemySpawner(enemies);
    }

    public bool PrepareDirectRun(CharacterData character)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        return PrepareDirectRun(character, true);
#else
        return PrepareDirectRun(character, false);
#endif
    }

    internal bool PrepareDirectRun(CharacterData character, bool allowDevelopment)
    {
        RunStateManager runState = RunStateManager.Instance;

        if (runState != null && runState.CurrentSector != null && runState.OrbitalStationState != null)
            return true;

        if (!allowDevelopment)
            return false;

        if (devStageProfile == null ||
            devWorldRule == null ||
            devLocalAnomaly == null)
        {
            Debug.LogError(
                "[DevRunBootstrap] Direct MVP play configuration is missing.",
                this
            );
            return false;
        }

        if (devStageProfile.SectorNumber != 1)
        {
            Debug.LogError(
                "[DevRunBootstrap] devStageProfile must describe sector 1.",
                this
            );
            return false;
        }

        runState = RunStateManager.EnsureExists();
        runState.BeginNewRun(character, null, devStageProfile, devWorldRule, devLocalAnomaly, true);

        Debug.Log(
            "[DevRunBootstrap] Created Sector 1 for direct MVP play.",
            this
        );
        return true;
    }

    private void Start()
    {
        if (characters == null || enemySpawner == null || exploration == null ||
            runFlowController == null || anomalyController == null || worldRuleController == null ||
            threatController == null || gameplayArea == null || eventSpawner == null || explorationConfig == null)
        {
            Debug.LogError("[LevelModifiersApplier] Authored scene-host references are missing.", this);
            enabled = false;
            return;
        }
        if (characters.SpawnedPlayer != null) InitializeForPlayer(characters.SpawnedPlayer);
        else characters.CharacterSpawned += InitializeForPlayer;
    }

    private void InitializeForPlayer(GameObject player)
    {
        characters.CharacterSpawned -= InitializeForPlayer;
        worldRuleController.BindPlayer(player);
        var run = RunStateManager.Instance;
        var sector = run.CurrentSector;
        if (run.IsFiringRange)
        {
            enemySpawner.StopSpawning();
            eventSpawner.ConfigureSiteControlledMode(0);
            runFlowController.BindEnemySpawner(enemySpawner);
            runFlowController.InitializeSector(sector.StageProfile, false);
            IsInitialized = true;
            return;
        }
        if (run.IsTrialRun) { IsInitialized = InitializeTrial(sector); return; }
        run.RouteGraph ??= runFlowController.LevelChoice.CreateGraph(sector.WorldRule, run.CurrentConfig.WorldRule != null);
        if (sector.SectorNumber == RunRoute.FirstSector && sector.RouteNode == null)
        {
            enemySpawner.StopSpawning();
            IsAwaitingFirstRoute = true;
            StartCoroutine(PresentFirstRoute());
            return;
        }
        ApplySelectedNode();
    }

    private bool InitializeTrial(RunSector sector)
    {
        LocalAnomalyData stasis = null, berserk = null;
        foreach (var data in explorationConfig.NormalAnomalies)
        {
            if (data == null) continue;
            if (data.AnomalyType == LocalAnomalyType.Stasis) stasis = data;
            if (data.AnomalyType == LocalAnomalyType.Berserk) berserk = data;
        }
        var waves = new[] { stasis, explorationConfig.GravityAnomaly, berserk };
        if (stasis == null || waves[1] == null || berserk == null)
        {
            Debug.LogError("[Trial] Authored anomaly waves are missing.", this);
            RunEndService.Instance?.ReturnToBunker();
            return false;
        }
        enemySpawner.SetSpawnProfile(sector.SpawnProfile, sector.StageProfile.SectorNumber);
        worldRuleController.Apply(sector.WorldRule);
        eventSpawner.ConfigureSiteControlledMode(0); // No timed events or surface rewards.
        runFlowController.BindEnemySpawner(enemySpawner);
        runFlowController.InitializeTrial(sector.StageProfile, wave =>
        {
            float pressure = 1f + .35f * wave;
            enemySpawner.SetLevelScaling(sector.EnemyHealthMultiplier, sector.EnemySpeedMultiplier,
                sector.SpawnPressureMultiplier * pressure);
            if (localTrialArena != null) localTrialArena.ApplyWave(waves[wave], wave);
            else anomalyController.Apply(waves[wave], false);
        }, includeWorldHazards: localTrialArena == null);
        ExperienceManager.Instance?.SetLevelXpGainMultiplier(sector.ExperienceGainMultiplier);
        enemySpawner.ResumeSpawning();
        return true;
    }

    private IEnumerator PresentFirstRoute()
    {
        yield return null;
        var choice = runFlowController.LevelChoice;
        while (!choice.CanChoose) yield return null;
        choice.TryShowInitialChoice(() =>
        {
            IsAwaitingFirstRoute = false;
            ApplySelectedNode();
            if (IsInitialized) enemySpawner.ResumeSpawning();
        });
    }

    private void OnDestroy()
    {
        if (characters != null) characters.CharacterSpawned -= InitializeForPlayer;
    }

    private void ApplySelectedNode()
    {
        RunStateManager runState = RunStateManager.Instance;
        RunSector sector = runState != null
            ? runState.CurrentSector
            : null;

        if (sector != null)
        {
            IsInitialized = ApplyCurrentSector(sector);

#if UNITY_EDITOR
            LogSectorRuntime(sector);
#endif
            return;
        }

        Debug.LogError(
            "[LevelModifiersApplier] CurrentSector is missing. " +
            "No level modifiers were applied.",
            this
        );
    }

#if UNITY_EDITOR
    private static void LogSectorRuntime(RunSector sector)
    {
        Debug.Log(
            "[SectorRuntime]\n" +
            "Source=RunSector\n" +
            $"Sector={sector.SectorNumber}\n" +
            $"StageProfile='{GetAssetName(sector.StageProfile)}'\n" +
            $"WorldRule='{GetAssetName(sector.WorldRule)}'\n" +
            $"LocalAnomaly='{GetAssetName(sector.LocalAnomaly)}'"
        );
    }

    private static string GetAssetName(Object asset)
    {
        return asset != null ? asset.name : "<null>";
    }
#endif

    private bool ApplyCurrentSector(RunSector sector)
    {
        enemySpawner?.SetSpawnProfile(
            sector.SpawnProfile,
            sector.StageProfile.SectorNumber
        );
        enemySpawner?.SetLevelScaling(
            sector.EnemyHealthMultiplier *
                GetWorldRuleEnemyHealthMultiplier(sector.WorldRule),
            sector.EnemySpeedMultiplier,
            sector.SpawnPressureMultiplier
        );
        if (!TutorialController.IsTutorialSector) worldRuleController?.Apply(sector.WorldRule);
        runFlowController.BindEnemySpawner(enemySpawner);
        runFlowController.InitializeSector(sector.StageProfile);
        runFlowController.ApplyLevelMechanics();
        ExperienceManager.Instance?.SetLevelXpGainMultiplier(
            sector.ExperienceGainMultiplier
        );

        if (TutorialController.IsTutorialSector || RunRoute.IsExplorationSector(sector.SectorNumber))
            return ApplyExplorationSector();
        return true;
    }

    private bool ApplyExplorationSector()
    {
        return exploration.Initialize(
            RunStateManager.Instance?.CurrentConfig.LayoutProfile ?? explorationConfig,
            gameplayArea,
            enemySpawner,
            eventSpawner,
            anomalyController,
            runFlowController
        );
    }

    private static float GetWorldRuleEnemyHealthMultiplier(
        WorldRuleData rule)
    {
        return rule != null ? rule.EnemyHealthMultiplier : 1f;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool DebugApplyCaptureWorldRule(WorldRuleData rule)
    {
        var run = RunStateManager.Instance;
        if (!IsInitialized || run == null || run.IsRunEnded || worldRuleController == null || enemySpawner == null)
            return false;
        var sector = run.CurrentSector;
        enemySpawner.SetLevelScaling(sector.EnemyHealthMultiplier * GetWorldRuleEnemyHealthMultiplier(rule),
            sector.EnemySpeedMultiplier, sector.SpawnPressureMultiplier);
        worldRuleController.Apply(rule);
        return true;
    }
#endif

}
