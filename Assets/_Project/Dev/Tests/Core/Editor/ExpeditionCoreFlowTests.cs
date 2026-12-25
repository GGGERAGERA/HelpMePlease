#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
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

public sealed class ExpeditionCoreFlowTests
{
    private const string BackupKey = "Subject42.ExpeditionCoreFlow.Backup";
    [Serializable] private sealed class Backup { public string mapKey, mapJson; public bool hadMap; public List<string> receipts = new(); }
    private static T Read<T>(Object target, string field) => (T)target.GetType()
        .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    [SetUp] public void Preserve()
    {
        // NUnit repeats SetUp around Unity domain transitions. Keep the original
        // user's preferences, rather than backing up our own temporary test state.
        if (!string.IsNullOrEmpty(SessionState.GetString(BackupKey, ""))) return;
        CoreTestSupport.PreservePreferences();
        var map = AssetDatabase.LoadAssetAtPath<SurfaceMapDefinition>("Assets/_Project/Data/SurfaceMap/SurfaceMap_MVP.asset");
        string key = PlayerPrefsSurfaceMapStorage.KeyPrefix + map.Id;
        SessionState.SetString(BackupKey, JsonUtility.ToJson(new Backup { mapKey = key, hadMap = PlayerPrefs.HasKey(key), mapJson = PlayerPrefs.GetString(key) }));
        Directory.CreateDirectory(ExpeditionCoreAuthoring.Output);
        File.WriteAllText(ExpeditionCoreAuthoring.Output + "/preferences-original.json", SessionState.GetString("Subject42.Core.Preferences", ""));
        File.WriteAllText(ExpeditionCoreAuthoring.Output + "/map-original.json", SessionState.GetString(BackupKey, ""));
        PlayerPrefs.DeleteKey(key); PlayerPrefs.DeleteKey(CurrencyManager.CoresKey);
        foreach (var sector in map.Sectors) PlayerPrefs.DeleteKey(CurrencyManager.CoreRewardReceiptPrefix + "first/" + map.Id + "/" + sector.Id);
        PlayerPrefs.Save();
    }
    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
        RestoreExtraPreferences();
    }
    public static void RestoreExtraPreferences()
    {
        if (string.IsNullOrEmpty(SessionState.GetString(BackupKey, ""))) return;
        var backup = JsonUtility.FromJson<Backup>(SessionState.GetString(BackupKey, ""));
        if (backup.hadMap) PlayerPrefs.SetString(backup.mapKey, backup.mapJson); else PlayerPrefs.DeleteKey(backup.mapKey);
        foreach (var receipt in backup.receipts) PlayerPrefs.DeleteKey(CurrencyManager.CoreRewardReceiptPrefix + receipt);
        PlayerPrefs.Save(); SessionState.EraseString(BackupKey);
    }
    private static void RememberReceipts()
    {
        var run = RunStateManager.Instance.Expedition;
        var backup = JsonUtility.FromJson<Backup>(SessionState.GetString(BackupKey, ""));
        backup.receipts.Add(run.Snapshot.RunToken + "/task"); backup.receipts.Add(run.Snapshot.RunToken + "/sector");
        SessionState.SetString(BackupKey, JsonUtility.ToJson(backup));
    }
    private static IEnumerator Capture(string name)
    {
        Directory.CreateDirectory(ExpeditionCoreAuthoring.Output);
        ScreenCapture.CaptureScreenshot(ExpeditionCoreAuthoring.Output + "/" + name + ".png");
        yield return null;
    }
    private static IEnumerator BunkerReady() => CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
        !SceneTransitionOverlay.IsTransitioning && Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true });
    private static IEnumerator Deploy(bool withTask, bool capture = false)
    {
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        var map = starter.SurfaceMap;
        string routeId = map.GetStatus("A1") == SurfaceSectorStatus.Completed ? "A2" : "A1";
        Assert.That(map.TrySelect(routeId), Is.True);
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        // Enter through the current route graph, not the retired direct-selection map.
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
        yield return null;
        var graph = Read<RunRouteGraph>(starter, "surfaceGraph");
        var entry = graph.Entries.Single(node => ((SurfaceSectorDefinition)typeof(RouteNode).GetProperty("Expedition", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(node)).Id == routeId);
        var routeButton = GameObject.Find($"Route location {entry.SectorNumber}-{entry.Row+1}").GetComponent<Button>();
        routeButton.onClick.Invoke(); yield return null;
        Read<Button>(Object.FindFirstObjectByType<SurfaceRouteCard>(), "launch").onClick.Invoke();
        yield return null;
        var picker = Object.FindFirstObjectByType<ExpeditionTaskPicker>(); Assert.That(picker, Is.Not.Null);
        var hint = Read<TMP_Text>(picker,"hint"); hint.ForceMeshUpdate();
        Assert.That(hint.isTextOverflowing, Is.False, "The death-persistence rule must be fully readable.");
        var launch = Read<Button>(picker,"launchButton");
        Assert.That(map.SelectedTask, Is.Null, "Every new expedition requires a fresh selection.");
        Assert.That(launch.interactable, Is.False);
        launch.onClick.Invoke();
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False, "Programmatic click must not bypass selection.");
        Assert.That(picker.GetComponentsInChildren<Transform>(true).Any(t => t.name == "WithoutTask"), Is.False);
        string taskId = withTask ? "hunter" : "traveller";
        var choice = picker.GetComponentsInChildren<ExpeditionTaskChoice>().Single(row =>
            Read<TMP_Text>(row,"title").text == SurfaceMapBriefing.Text("task." + taskId + ".title"));
        choice.Button.onClick.Invoke();
        Assert.That(map.SelectedTask.Id, Is.EqualTo(taskId));
        Assert.That(launch.interactable, Is.True);

        if (capture)
        {
            yield return Capture("task-picker");
            var row = picker.GetComponentsInChildren<ExpeditionTaskChoice>().First();
            var frame = Read<Graphic>(row, "frame");
            var resting = frame.color;
            var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
            UnityEngine.EventSystems.ExecuteEvents.Execute(row.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
            Assert.That((Color32)frame.color, Is.EqualTo(Subject42UITheme.Cyan));
            yield return Capture("task-hover");
            UnityEngine.EventSystems.ExecuteEvents.Execute(row.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerExitHandler);
            Assert.That(frame.color, Is.EqualTo(resting));
        }
        Read<Button>(picker,"launchButton").onClick.Invoke();
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP" && !SceneTransitionOverlay.IsTransitioning &&
            Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized: true });
        RememberReceipts();
        Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().AddMaxHealth(1000000);
        Assert.That(RunStateManager.Instance.IsDevelopmentRun, Is.False);
    }
    private static IEnumerator Win()
    {
        var run = RunStateManager.Instance;
        // Use the current real sector chain; the old synthetic final profile no longer has boss dependencies.
        for (int sector = 1; sector <= RunRoute.FinalSector; sector++)
        {
            Assert.That(run.CurrentSector.SectorNumber, Is.EqualTo(sector));
            Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            yield return CoreTestSupport.LeaveSectorViaExit();
            if (sector == RunRoute.FinalSector) break;
            var choices = Object.FindFirstObjectByType<LevelChoiceManager>();
            yield return CoreTestSupport.Await(() => choices.IsChoosing);
            Assert.That(choices.DebugSelectFirstRule(), Is.True);
            yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning && run.CurrentSector.SectorNumber == sector+1 && RunFlowController.Instance is { Phase: RunPhase.NormalSector });
        }
        var flow = RunFlowController.Instance;
        yield return CoreTestSupport.Await(() => flow.FinalBoss != null && flow.Phase == RunPhase.FinalBossCombat);
        flow.FinalBoss.TakeDamage(flow.FinalBoss.CurrentHealth * 2, flow.FinalBoss.transform.position);
        yield return BunkerReady();
    }
    [UnityTest] public IEnumerator FirstSurfaceReturnRevealsOptionalBunkerRooms()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        PlayerPrefs.DeleteKey("META_FIRST_SURFACE_RETURN");
        yield return CoreTestSupport.LoadBunker();
        AssertOptionalRooms(false);
        var actor = PlayerRuntimeReference.PlayerTransform;
        Vector3 start = actor.position;
        actor.position = new Vector3(-9, 2.2f, start.z);
        yield return new WaitForSecondsRealtime(.8f);
        yield return Capture("bunker-locked-character-room");
        actor.position = start;
        yield return Deploy(false);
        RunEndService.Instance.ReturnToBunker();
        yield return BunkerReady();
        Assert.That(PlayerPrefs.GetInt("META_FIRST_SURFACE_RETURN"), Is.EqualTo(1));
        AssertOptionalRooms(true);
        var returnedActor = PlayerRuntimeReference.PlayerTransform;
        returnedActor.position = new Vector3(5, -17.5f, returnedActor.position.z);
        yield return new WaitForSecondsRealtime(.8f);
        yield return Capture("bunker-restored-upgrade-table");
    }

    private static void AssertOptionalRooms(bool open)
    {
        var rooms = Object.FindObjectsByType<BunkerRoomAccess>(FindObjectsSortMode.None);
        Assert.That(rooms.Length, Is.EqualTo(6), "Six optional rooms reveal after the first real surface return.");
        foreach (var room in rooms)
        {
            Assert.That(room.Unlocked, Is.EqualTo(open), room.name);
            Assert.That(Read<GameObject>(room, "closedFog").activeSelf, Is.EqualTo(!open), room.name);
            Assert.That(Read<BunkerGateVisual>(room, "gate").IsUnlocked, Is.EqualTo(open), room.name);
        }
        Assert.That(Object.FindFirstObjectByType<BunkerTrialRoom>().enabled, Is.EqualTo(open), "Physical trial is also gated.");
        var stations = Object.FindObjectsByType<BunkerStation>(FindObjectsSortMode.None);
        foreach (var kind in new[] { BunkerStationType.Upgrade, BunkerStationType.AnomalyStabilizer })
        {
            var table = stations.Single(s => Read<BunkerStationType>(s, "stationType") == kind);
            Assert.That(table.name, Does.Contain(kind == BunkerStationType.Upgrade ? "p_bunkerUpgrade1" : "p_AnomalyTable1"));
            Assert.That(table.CanInteract, Is.EqualTo(open));
        }
        Assert.That(stations.Single(s => Read<BunkerStationType>(s, "stationType") == BunkerStationType.StartRun).CanInteract, Is.True);
    }

    [UnityTest] public IEnumerator PaidContractDeathRetryKeepsContractAndSettlesOnce()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        // Allocate captured callbacks only after Unity reloads the domain.
        yield return VerifyPaidContractRetry();
    }

    private static IEnumerator VerifyPaidContractRetry()
    {
        yield return CoreTestSupport.LoadBunker();
        LocalizationService.EnsureExists().SetLanguage(GameLanguage.Russian);
        yield return Deploy(true);
        var run = RunStateManager.Instance;
        Assert.That(run, Is.Not.Null, "Production run state must survive the transition.");
        Assert.That(CurrencyManager.Instance, Is.Not.Null, "Persistent currency must survive the transition.");
        Assert.That(run.Expedition, Is.Not.Null);
        Assert.That(run.Expedition.Task, Is.Not.Null);
        int beforeGold = CurrencyManager.Instance.TotalGold;
        int oldId = run.RunId;
        string contract = run.Expedition.Task.Id;
        while (RunStatsManager.Instance.Kills < 75) RunStatsManager.Instance.AddKill();
        var health = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>();
        typeof(PlayerHealth).GetField("isInvulnerable", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(health, false);
        Assert.That(health.TakeDamage(1000000000, Vector2.zero), Is.True);
        int earned = run.GetRunSummarySnapshot(RunEndReason.PlayerDied).GoldEarned;
        Assert.That(earned, Is.GreaterThan(0));
        yield return new WaitForSecondsRealtime(.9f);
        var death = Object.FindFirstObjectByType<DeathResultPresentation>();
        var retry = Read<Button>(death, "restartButton");
        Assert.That(retry.GetComponentInChildren<TMP_Text>().text, Is.EqualTo(LocalizationService.Instance.Get("result.retryContract")));
        Assert.That(Read<TMP_Text>(death, "gold").text, Is.EqualTo(earned.ToString()));
        var back = Read<Button>(death, "bunkerButton");
        Assert.That(back.targetGraphic.color, Is.EqualTo(Color.white), "A native tint button must not multiply a second dark face color.");
        Assert.That(retry.targetGraphic.color, Is.EqualTo(Color.white));
        Assert.That(((Image)back.targetGraphic).overrideSprite, Is.SameAs(((Image)back.targetGraphic).sprite));
        foreach (var button in new[] { back, retry })
        {
            var face = (Image)button.targetGraphic;
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(face.sprite, out string guid, out long spriteId), Is.True);
            Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"), $"{button.name}: {face.sprite.name}");
            Assert.That(spriteId, Is.EqualTo(1787446774L), button.name);
        }
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        back.OnPointerEnter(pointer);
        yield return new WaitForSecondsRealtime(.15f);
        Assert.That(back.targetGraphic.canvasRenderer.GetColor().grayscale, Is.GreaterThan(back.colors.normalColor.grayscale + .3f));
        Assert.That(back.GetComponentInChildren<TMP_Text>().canvasRenderer.GetColor().grayscale, Is.LessThan(.3f));
        yield return Capture("death-neon-hover");
        back.OnPointerExit(pointer);
        yield return new WaitForSecondsRealtime(.15f);
        yield return Capture("death-neon");
        retry.onClick.Invoke();
        retry.onClick.Invoke();
        yield return CoreTestSupport.Await(() => run.RunId != oldId && !SceneTransitionOverlay.IsTransitioning &&
            Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized: true });
        RememberReceipts();
        Assert.That(run.Expedition.Task.Id, Is.EqualTo(contract));
        var configProperty = typeof(RunStateManager).GetProperty(nameof(RunStateManager.CurrentConfig));
        var selectedConfig = run.CurrentConfig;
        try
        {
            configProperty.SetValue(run, RunConfig.Default);
            Assert.That(run.CanRetryCurrentRun, Is.False, "A legacy taskless surface config cannot repeat.");
            Assert.That(run.RestartRun(RunEndReason.PlayerDied, run.RunId), Is.False);
        }
        finally { configProperty.SetValue(run, selectedConfig); }
        Assert.That(run.Expedition.IsCompleted, Is.False);
        Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(beforeGold + earned));
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(2));
        RunEndService.Instance.ReturnToBunker();
        yield return BunkerReady();
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(2));
    }
    [UnityTest] public IEnumerator SelectedTaskPaysBeforeRealDeathRepeatsOnVictoryAndReloadsInNewSession()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        LocalizationService.EnsureExists().SetLanguage(GameLanguage.Russian);
        yield return Deploy(true, true);
        var run = RunStateManager.Instance;
        var hud = Object.FindFirstObjectByType<ExpeditionTaskHud>();
        Assert.That(hud, Is.Not.Null);
        while (RunStatsManager.Instance.Kills < 74) RunStatsManager.Instance.AddKill();
        Assert.That(run.Expedition.IsCompleted, Is.False);
        yield return null;
        Assert.That(Read<TMP_Text>(hud,"progress").text, Does.Contain("74/75"));
        yield return Capture("task-progress");
        RunStatsManager.Instance.AddKill();
        Assert.That(run.Expedition.IsCompleted, Is.True);
        Assert.That(PlayerPrefs.GetInt(CurrencyManager.CoresKey), Is.EqualTo(2));
        var health = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>();
        typeof(PlayerHealth).GetField("isInvulnerable",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(health,false);
        Assert.That(health.TakeDamage(1000000000,Vector2.zero), Is.True);
        Assert.That(health.IsDead, Is.True);
        Assert.That(PlayerPrefs.GetInt(CurrencyManager.CoresKey), Is.EqualTo(2));
        Assert.That(run.GetRunSummarySnapshot(RunEndReason.PlayerDied).Cores.Total, Is.EqualTo(2));
        // The game is paused at death; allow the unscaled visual beat to finish before the real click.
        yield return new WaitForSecondsRealtime(.9f);
        yield return Capture("death-paid-task");
        var death = Object.FindFirstObjectByType<DeathResultPresentation>();
        Assert.That(death, Is.Not.Null);
        Assert.That(Read<RectTransform>(death,"window").gameObject.activeInHierarchy, Is.True);
        Read<Button>(death,"bunkerButton").onClick.Invoke();
        yield return BunkerReady();
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(2));
        yield return Deploy(true);
        while (RunStatsManager.Instance.Kills < 75) RunStatsManager.Instance.AddKill();
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(4));
        yield return Win();
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(6));
        var paid = JsonUtility.FromJson<ExpeditionCoreRewards>(PlayerPrefs.GetString(ExpeditionTaskRun.LastRewardsKey));
        Assert.That(paid.TaskCores, Is.EqualTo(2)); Assert.That(paid.SectorCores, Is.EqualTo(1)); Assert.That(paid.FirstClearCores, Is.EqualTo(1));
        yield return new WaitForSecondsRealtime(.6f);
        yield return Capture("victory-core-summary");
        yield return Deploy(false);
        Assert.That(RunStateManager.Instance.Expedition.Task.Id, Is.EqualTo("traveller"));
        yield return null;
        Assert.That(Read<CanvasGroup>(Object.FindFirstObjectByType<ExpeditionTaskHud>(),"content").alpha, Is.GreaterThan(0f));
        var contractConfig = RunStateManager.Instance.CurrentConfig;
        Assert.That(contractConfig.SectorId, Is.EqualTo("A2"), "The production route advances after A1 is discovered.");
        int expected = CurrencyManager.Instance.TotalCores + contractConfig.VictoryCores + contractConfig.FirstClearCores + contractConfig.ExpeditionTask.RewardCores;
        SessionState.SetInt(BackupKey + ".Expected", expected);
        yield return Win();
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(expected));
        var traveller = JsonUtility.FromJson<ExpeditionCoreRewards>(PlayerPrefs.GetString(ExpeditionTaskRun.LastRewardsKey));
        Assert.That(traveller.TaskCores, Is.EqualTo(2));
        Assert.That(traveller.FirstClearCores, Is.EqualTo(contractConfig.FirstClearCores));
        yield return new ExitPlayMode();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        int savedExpected = SessionState.GetInt(BackupKey + ".Expected", -1);
        SessionState.EraseInt(BackupKey + ".Expected");
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(savedExpected), "A fresh service/session must load the persisted cores.");
        Assert.That(MetaProgressionManager.Instance.SurfaceMap.GetStatus("A1"), Is.EqualTo(SurfaceSectorStatus.Completed));
        var bunkerHud = Object.FindFirstObjectByType<BunkerHudView>();
        Assert.That(Read<HudIconNumber>(bunkerHud,"cores").GetComponentInChildren<TMP_Text>().text, Is.EqualTo(savedExpected.ToString()));
        yield return Capture("bunker-cores-after-reload");
    }
}
#endif
