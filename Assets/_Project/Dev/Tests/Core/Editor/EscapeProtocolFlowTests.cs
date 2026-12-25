#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class EscapeProtocolFlowTests
{
    const string ProfileKey = "Subject42.EscapeProtocolFlow.Session";
    const string StartSceneKey = "Subject42.EscapeProtocolFlow.StartScene";

    // Entering Edit Mode discards the whole sandbox. Carry the actual saved progress
    // into the second Play Mode without ever touching the developer's profile.
    [Serializable]
    sealed class SavedProgress
    {
        public string protocol, mapKey, map;
        public int access, announcedAccess, cores, gold;
    }

    static T Read<T>(Object owner, string field) =>
        (T)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);

    static void PrepareBunker(bool reload)
    {
        PlayerPrefs.BeginSandbox(true);
        if (!reload)
            SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        if (reload)
        {
            var saved = JsonUtility.FromJson<SavedProgress>(SessionState.GetString(ProfileKey, ""));
            Assert.That(saved, Is.Not.Null);
            PlayerPrefs.SetString(MetaProgressionManager.EscapeProtocolKey, saved.protocol);
            PlayerPrefs.SetString(saved.mapKey, saved.map);
            PlayerPrefs.SetInt(MetaProgressionManager.EscapeAccessKey, saved.access);
            PlayerPrefs.SetInt(MetaProgressionManager.EscapeAnnouncedAccessKey, saved.announcedAccess);
            PlayerPrefs.SetInt(CurrencyManager.CoresKey, saved.cores);
            PlayerPrefs.SetInt("TOTAL_GOLD", saved.gold);
        }
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(EscapeProtocolTests.BunkerPath);
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        RestoreExtraPreferences();
    }

    public static void RestoreExtraPreferences()
    {
        string previous = SessionState.GetString(StartSceneKey, null);
        if (previous == null) return;
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous)
            ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
        SessionState.EraseString(StartSceneKey);
        SessionState.EraseString(ProfileKey);
        PlayerPrefs.EndSandbox();
    }

    static void Seed(int cores) =>
        Assert.That(CurrencyManager.Instance.TryGrantCoresOnce("qa_escape_flow_" + cores, cores, () => { }), Is.True);

    static IEnumerator Capture(string name)
    {
        Canvas.ForceUpdateCanvases();
        yield return null;
        ScreenCapture.CaptureScreenshot(EscapeProtocolAuthoring.Output + "/" + name + ".png");
        yield return null;
    }

    static IEnumerator Ready(string scene) => CoreTestSupport.Await(() =>
        SceneManager.GetActiveScene().name == scene && !SceneTransitionOverlay.IsTransitioning &&
        ProductionSceneComposition.Active is { IsReady: true } &&
        (scene != "MVP" || Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized: true }));

    [UnityTest, Timeout(240000)]
    public IEnumerator TerminalFundingAndFinalVictoryAcrossSessions()
    {
        Directory.CreateDirectory(EscapeProtocolAuthoring.Output);
        PrepareBunker(false);
        yield return new EnterPlayMode();
        yield return Ready(RunEndService.BunkerSceneName);
        yield return FundAtTerminal();
        yield return LaunchRoute(true);
        yield return TravelToFinalSector();
        yield return CompleteRequiredRelay();
        yield return VerifyVictory();
        yield return new ExitPlayMode();

        PrepareBunker(true);
        yield return new EnterPlayMode();
        yield return Ready(RunEndService.BunkerSceneName);
        yield return VerifyReloadAndNormalExpedition();
    }

    static void Click(Button button)
    {
        Assert.That(button.isActiveAndEnabled && button.IsInteractable(), Is.True, button.name);
        button.onClick.Invoke();
    }

    static IEnumerator FundAtTerminal()
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        var meta = MetaProgressionManager.Instance;
        var map = meta.SurfaceMap;
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        Assert.That(meta.CurrentEscapeStage, Is.Zero);
        Assert.That(map.GetStatus("F1"), Is.EqualTo(SurfaceSectorStatus.Locked));
        Assert.That(map.TrySelect("F1"), Is.False);
        panels.OpenDepthSelect(Object.FindFirstObjectByType<BunkerRunStarter>().transform);
        yield return null;
        Assert.That(GameObject.Find("Route location 1-1"), Is.Not.Null);
        Assert.That(GameObject.Find("Route variant"), Is.Null, "The unfunded route must not be offered.");
        panels.CloseAll(false);
        yield return null;
        var station = Object.FindObjectsByType<BunkerStation>(FindObjectsSortMode.None).Single(s =>
            new SerializedObject(s).FindProperty("stationType").intValue == (int)BunkerStationType.EscapeProtocol);
        Assert.That(station.CanInteract, Is.True);
        Seed(3);
        station.Interact();
        yield return null;
        var view = Object.FindFirstObjectByType<EscapeProtocolView>();
        Assert.That(Read<GameObject>(view, "projectWindow").activeInHierarchy, Is.True);
        AssertStoryBriefing(view, "restore_access");
        var invest = Read<Button>(view, "investButton");
        Click(invest);
        Assert.That(meta.GetEscapeInvestment(0), Is.EqualTo(3));
        Assert.That(CurrencyManager.Instance.TotalCores, Is.Zero);
        meta.ReloadFromStorage();
        Assert.That(meta.GetEscapeInvestment(0), Is.EqualTo(3));
        AssertStoryBriefing(view, "restore_access");
        yield return Capture("escape-protocol-terminal");
        foreach (string field in new[] { "projectTitle", "projectStages", "projectProgress", "projectNext", "projectBalance", "investLabel" })
        {
            var text = Read<TMP_Text>(view, field);
            text.ForceMeshUpdate();
            Assert.That(text.isTextOverflowing, Is.False, field);
        }
        panels.CloseAll(false);
        yield return null;
        var hud = Object.FindFirstObjectByType<BunkerHudView>();
        Assert.That(Read<TMP_Text>(hud, "objectiveText").text, Does.Contain("3/5"));

        Seed(27);
        station.Interact();
        yield return null;
        var costs = new[] { 5, 10, 15 };
        for (int stage = 0; stage < costs.Length; stage++)
        {
            Assert.That(map.TrySelect("F1"), Is.False);
            Click(invest);
            yield return null;
            Assert.That(meta.CurrentEscapeStage, Is.EqualTo(stage + 1));
            Assert.That(meta.GetEscapeInvestment(stage), Is.EqualTo(costs[stage]));
            if (stage < costs.Length - 1)
            {
                AssertStoryBriefing(view, stage == 0 ? "prepare_protocol" : "final_clearance");
                yield return Capture("escape-briefing-" + (stage + 1));
            }
        }
        Assert.That(meta.EscapeProtocolFunded, Is.True);
        Assert.That(invest.IsInteractable(), Is.False);
        Assert.That(Read<TMP_Text>(view, "projectNext").isActiveAndEnabled, Is.True);
        Assert.That(CurrencyManager.Instance.TotalCores, Is.Zero);
        Assert.That(map.GetStatus("F1"), Is.EqualTo(SurfaceSectorStatus.Available));
        Assert.That(map.GetStatus("A1"), Is.Not.EqualTo(SurfaceSectorStatus.Locked));
        panels.CloseAll(false);
        yield return null;
    }

    static void AssertStoryBriefing(EscapeProtocolView view, string stage)
    {
        var text = Read<TMP_Text>(view, "projectNext");
        var language = LocalizationService.Instance;
        var original = language.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                language.SetLanguage(locale);
                Assert.That(text.isActiveAndEnabled, Is.True, "Intermediate core projects must show a story briefing.");
                Assert.That(text.text, Is.EqualTo(language.Get("escape.briefing." + stage)));
                text.ForceMeshUpdate();
                Assert.That(text.isTextOverflowing, Is.False, locale + " stage " + stage);
            }
        }
        finally { language.SetLanguage(original); }
    }

    static IEnumerator LaunchRoute(bool escape)
    {
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
        yield return null;
        if (escape)
        {
            Click(GameObject.Find("Route variant").GetComponent<Button>());
            yield return null;
        }
        Click(GameObject.Find("Route location 1-1").GetComponent<Button>());
        yield return null;
        Click(GameObject.Find("Route confirm").GetComponent<Button>());
        yield return null;
        var tasks = Object.FindFirstObjectByType<ExpeditionTaskPicker>();
        Assert.That(tasks, Is.Not.Null);
        var deploy = Read<Button>(tasks, "launchButton");
        Assert.That(deploy.interactable, Is.False, "Funded F1 and ordinary A1 both require a newly selected task.");
        deploy.onClick.Invoke();
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False);
        CoreTestSupport.ChooseContract(tasks);
        Assert.That(deploy.interactable, Is.True);
        Click(Read<Button>(tasks, "launchButton"));
        yield return Ready("MVP");

        var run = RunStateManager.Instance;
        Assert.That(run.CurrentConfig.SectorId, Is.EqualTo(escape ? "F1" : "A1"));
        Assert.That(run.CurrentConfig.IsEscapeFinal, Is.EqualTo(escape));
        Assert.That(run.CurrentSector.SectorNumber, Is.EqualTo(1));
        Assert.That(run.CurrentSector.RouteNode, Is.Not.Null);
        Assert.That(run.IsDevelopmentRun, Is.False);
        Assert.That(run.Expedition, Is.Not.Null);
    }

    static IEnumerator TravelToFinalSector()
    {
        var run = RunStateManager.Instance;
        Assert.That(run.CurrentConfig.RequiredFinalEvent, Is.TypeOf<OrbitalRelayEvent>());
        Assert.That(run.CurrentConfig.Content.GuaranteedEvents, Does.Contain(run.CurrentConfig.RequiredFinalEvent));
        for (int sector = 1; sector <= RunRoute.FinalSector; sector++)
        {
            Assert.That(run.CurrentConfig.IsEscapeFinal, Is.True);
            Assert.That(run.CurrentSector.SectorNumber, Is.EqualTo(sector));
            Assert.That(run.FinalObjectiveSatisfied, Is.False, "An ordinary exit must never credit the required Relay.");
            var player = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
            player.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            if (sector == RunRoute.FinalSector) break;

            yield return CoreTestSupport.LeaveSectorViaExit();
            var choices = Object.FindFirstObjectByType<LevelChoiceManager>();
            yield return CoreTestSupport.Await(() => choices.IsChoosing);
            Assert.That(choices.DebugSelectFirstRule(), Is.True);
            yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning &&
                run.CurrentSector.SectorNumber == sector + 1 && RunFlowController.Instance is { Phase: RunPhase.NormalSector });
            yield return Ready("MVP");
        }
    }

    static IEnumerator CompleteRequiredRelay()
    {
        var run = RunStateManager.Instance;
        var flow = RunFlowController.Instance;
        // Advance only the clock. The production gate must still reject this real fifth-sector exit.
        typeof(RunFlowController).GetProperty(nameof(RunFlowController.SectorElapsedTime))
            .SetValue(flow, run.CurrentSector.Duration);
        yield return null;
        Assert.That(flow.ExitMinimumTimeRemaining, Is.Zero);
        Assert.That(flow.IsExitUnlocked, Is.False);
        Assert.That(flow.HandleExitReached(), Is.False);
        Assert.That(flow.CanDebugCompleteCurrentLevel, Is.False);
        Assert.That(flow.FinalBoss, Is.Null);

        var relay = Object.FindObjectsByType<OrbitalRelayEvent>(FindObjectsSortMode.None)
            .FirstOrDefault(e => e.SourcePrefab == run.CurrentConfig.RequiredFinalEvent && !e.IsCompleted);
        Assert.That(relay, Is.Not.Null, "The final route must place its guaranteed authored Relay.");
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var station = player.Station;
        var rig = station.Rig;
        var weapon = rig.Build.Items.First(w => w.IsWeapon);
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        void Move(Vector2 point)
        {
            body.position = point;
            body.transform.position = point;
            body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
        }
        var start = Read<CircleCollider2D>(relay, "startArea");
        Move(start.transform.TransformPoint(start.offset));
        yield return CoreTestSupport.Await(() => relay.CanInteract);
        OrbitalRelayResult? result = null;
        relay.Finished += value => result = value;
        relay.Interact();
        Assert.That(relay.IsStarted, Is.True);
        yield return Capture("escape-protocol-relay");

        // Align the real weapon body to each randomized node. Only the event's LateUpdate can score contacts.
        float deadline = Time.realtimeSinceStartup + 30f;
        while (relay != null && relay.Snapshot.Phase == OrbitalRelayPhase.Stabilization &&
               Time.realtimeSinceStartup < deadline)
        {
            Assert.That(flow.IsExitUnlocked, Is.False);
            Assert.That(relay.ActiveNode.TryGetContactCircle(out var node, out _), Is.True);
            Move(node);
            yield return null;
        }
        Assert.That(relay.Snapshot.StabilizationActivations, Is.EqualTo(relay.RequiredActivations));
        yield return CoreTestSupport.Await(() => result.HasValue);
        Assert.That(result.Value.Success, Is.True);
        Assert.That(run.FinalObjectiveSatisfied, Is.True);
        Assert.That(MetaProgressionManager.Instance.EscapeProtocolCompleted, Is.False);
        yield return CoreTestSupport.Await(() => UpgradeManager.Instance.IsChoosingUpgrade);
        yield return RewardScenarioAssertions.ClickDisplayedCardAndVerifyGrant();
        yield return CoreTestSupport.Await(() => flow.IsExitUnlocked);
    }

    static IEnumerator VerifyVictory()
    {
        var run = RunStateManager.Instance;
        var config = run.CurrentConfig;
        var flow = RunFlowController.Instance;
        yield return CoreTestSupport.LeaveSectorViaExit();
        yield return CoreTestSupport.Await(() => flow.FinalBoss != null && flow.Phase == RunPhase.FinalBossCombat);
        Assert.That(run.IsDevelopmentRun, Is.False);
        Assert.That(MetaProgressionManager.Instance.EscapeProtocolCompleted, Is.False);
        flow.FinalBoss.TakeDamage(flow.FinalBoss.CurrentHealth * 2, flow.FinalBoss.transform.position);
        yield return Ready(RunEndService.BunkerSceneName);

        var meta = MetaProgressionManager.Instance;
        Assert.That(meta.EscapeProtocolCompleted, Is.True);
        Assert.That(meta.SurfaceMap.GetStatus("F1"), Is.EqualTo(SurfaceSectorStatus.Completed));
        var presenter = Object.FindFirstObjectByType<BunkerRunSummaryPresenter>();
        yield return CoreTestSupport.Await(() => Read<RunSummary>(presenter, "displayedSummary") != null);
        var summary = Read<RunSummary>(presenter, "displayedSummary");
        Assert.That(summary.EndReason, Is.EqualTo(RunEndReason.Victory));
        Assert.That(summary.EscapeProtocolCompleted, Is.True);
        Assert.That(summary.Cores.SectorCores, Is.EqualTo(config.VictoryCores));
        Assert.That(summary.Cores.FirstClearCores, Is.EqualTo(config.FirstClearCores));
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(summary.Cores.Total));
        var title = Read<TMP_Text>(presenter, "displayedTitle");
        Assert.That(title.isActiveAndEnabled, Is.True);
        Assert.That(title.text, Is.EqualTo(LocalizationService.Instance.Get("escape.objective.completed")));
        yield return Capture("escape-protocol-completed");

        string mapKey = PlayerPrefsSurfaceMapStorage.KeyPrefix + meta.SurfaceMap.Definition.Id;
        SessionState.SetString(ProfileKey, JsonUtility.ToJson(new SavedProgress
        {
            protocol = PlayerPrefs.GetString(MetaProgressionManager.EscapeProtocolKey),
            mapKey = mapKey,
            map = PlayerPrefs.GetString(mapKey),
            access = PlayerPrefs.GetInt(MetaProgressionManager.EscapeAccessKey),
            announcedAccess = PlayerPrefs.GetInt(MetaProgressionManager.EscapeAnnouncedAccessKey),
            cores = PlayerPrefs.GetInt(CurrencyManager.CoresKey),
            gold = PlayerPrefs.GetInt("TOTAL_GOLD")
        }));
    }

    static IEnumerator VerifyReloadAndNormalExpedition()
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        var meta = MetaProgressionManager.Instance;
        Assert.That(meta.EscapeProtocolCompleted && meta.EscapeProtocolFunded, Is.True);
        Assert.That(meta.HasEscapeProtocolCompletionUpdate, Is.False);
        Assert.That(meta.HasEscapeUpdate, Is.False);
        Assert.That(meta.SurfaceMap.GetStatus("F1"), Is.EqualTo(SurfaceSectorStatus.Completed));
        var saved = JsonUtility.FromJson<SavedProgress>(SessionState.GetString(ProfileKey, ""));
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(saved.cores));
        Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(saved.gold));
        yield return LaunchRoute(false);
        Assert.That(RunStateManager.Instance.FinalObjectiveSatisfied, Is.True);
        RunEndService.Instance.ReturnToBunker();
        yield return Ready(RunEndService.BunkerSceneName);
        Assert.That(MetaProgressionManager.Instance.EscapeProtocolCompleted, Is.True);
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(saved.cores));
    }
}
#endif
