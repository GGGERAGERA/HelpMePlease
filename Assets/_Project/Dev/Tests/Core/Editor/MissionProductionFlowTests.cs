#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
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
using Object=UnityEngine.Object;

public sealed class MissionProductionFlowTests
{
    [Serializable] sealed class Preference { public string key,text; public bool exists,integer; public int number; }
    [Serializable] sealed class Backup { public List<Preference> values=new(); }
    const string BackupKey="Subject42.MissionFlow.Preferences";
    static T Read<T>(Object target,string field)=>(T)target.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(target);
    [SetUp] public void Preserve()
    {
        CoreTestSupport.PreservePreferences();
        var map=AssetDatabase.LoadAssetAtPath<SurfaceMapDefinition>(SurfaceMapProductionAuthoring.MapPath);
        var mission=AssetDatabase.LoadAssetAtPath<MissionDefinition>(MissionProductionAuthoring.MissionPath);
        var storage=new PlayerPrefsMissionStorage(map.Id); var saved=new Backup();
        foreach(string key in new[]{storage.Key,PlayerPrefsSurfaceMapStorage.KeyPrefix+map.Id,PlayerPrefsSurfaceMapStorage.KeyPrefix+map.Id+":content",CurrencyManager.GoldRewardReceiptPrefix+storage.ReceiptId(mission.MissionId)})
        {
            bool integer=key.StartsWith(CurrencyManager.GoldRewardReceiptPrefix,StringComparison.Ordinal);
            saved.values.Add(new Preference{key=key,exists=PlayerPrefs.HasKey(key),integer=integer,text=integer?null:PlayerPrefs.GetString(key),number=integer?PlayerPrefs.GetInt(key):0});
            PlayerPrefs.DeleteKey(key);
        }
        SessionState.SetString(BackupKey,JsonUtility.ToJson(saved)); PlayerPrefs.Save();
    }
    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup=CoreTestSupport.CleanupPlayMode(); while(cleanup.MoveNext())yield return cleanup.Current;
        RestoreExtraPreferences();
    }
    public static void RestoreExtraPreferences()
    {
        string backup=SessionState.GetString(BackupKey,"");
        if(!string.IsNullOrEmpty(backup))foreach(var item in JsonUtility.FromJson<Backup>(backup).values)
        { if(!item.exists)PlayerPrefs.DeleteKey(item.key); else if(item.integer)PlayerPrefs.SetInt(item.key,item.number); else PlayerPrefs.SetString(item.key,item.text); }
        PlayerPrefs.Save(); SessionState.EraseString(BackupKey);
    }
    [UnityTest] public IEnumerator OperatorToEventToRealBossVictoryToTurnInAndReload()
    {
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode(); yield return Exercise();
    }
    static IEnumerator Exercise()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName&&!SceneTransitionOverlay.IsTransitioning&&Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady:true });
        var meta=MetaProgressionManager.Instance; var map=meta.SurfaceMap; var missions=meta.Missions;
        var provider=Object.FindObjectsByType<MissionProvider>(FindObjectsSortMode.None).Single(); var definition=provider.GetMission();
        var authored=AssetDatabase.LoadAssetAtPath<MissionDefinition>(MissionProductionAuthoring.MissionPath);
        if(!authored.AvailableInProduction)
        {
            Assert.That(provider.HasActionableMission,Is.False,"Unavailable missions and target-locked offers are not actionable.");
            Assert.That(missions.Accept(authored.MissionId),Is.False);
            map.TrySelect(authored.TargetSectorId); Assert.That(map.TryBuildRunConfig(out var paused),Is.True);
            Assert.That(paused.Content.GuaranteedEvents,Is.Empty); Assert.That(paused.Content.Objectives,Is.Empty);
            yield break;
        }
        string id=definition.MissionId;
        Assert.That(missions.GetState(id),Is.EqualTo(MissionState.Available));
        var player=Read<Transform>(Object.FindFirstObjectByType<BunkerPlayerLoadoutController>(),"controlledPlayerRoot");
        player.position=provider.transform.position+new Vector3(20,-20); Physics2D.SyncTransforms();
        Assert.That(provider.CanInteract,Is.True,"Operator hover and click must be available at a distance like other bunker stations.");
        player.position=provider.transform.position+new Vector3(0,-1); Physics2D.SyncTransforms();
        Assert.That(provider.CanInteract,Is.True);
        var arrow=provider.transform.Find("PF_InteractionArrow");
        Assert.That(arrow,Is.Not.Null,"Operator must reuse the standard interaction arrow prefab.");
        Assert.That(arrow.gameObject.activeSelf,Is.True,"Available mission should show arrow.");
        var hover=provider.GetComponent<BunkerHoverOutline>(); hover.SetHovered(true);
        var stationMaterial=provider.GetComponent<SpriteRenderer>().material;
        Assert.That(stationMaterial.HasProperty("_EnableOutline"),Is.True);
        Assert.That(stationMaterial.GetFloat("_EnableOutline"),Is.EqualTo(1f));
        Assert.That(stationMaterial.GetColor("_OutlineColor"),Is.EqualTo(Color.white));
        hover.SetHovered(false); Assert.That(stationMaterial.GetFloat("_EnableOutline"),Is.Zero);
        Assert.That(Physics2D.OverlapPoint(provider.transform.position,1<<provider.gameObject.layer).GetComponent<BunkerInteractableCollider>().Interactable,Is.SameAs(provider));
        provider.Interact();
        var panel=Object.FindFirstObjectByType<BunkerMissionPanel>(); Assert.That(panel.IsOpen,Is.True);
        Read<Button>(panel,"actionButton").onClick.Invoke(); Assert.That(missions.GetState(id),Is.EqualTo(MissionState.Active)); Assert.That(arrow.gameObject.activeSelf,Is.True,"Functional operators keep their station arrow while a mission is active.");
        Read<Button>(panel,"leaveButton").onClick.Invoke(); Assert.That(panel.IsOpen,Is.False);
        map.Content.TryGetMarker(definition.TargetSectorId,out var marker); Assert.That(marker.Marker.icon,Is.EqualTo("!"));
        var exit=Object.FindObjectsByType<BunkerStation>(FindObjectsSortMode.None).First(s=>Read<BunkerStationType>(s,"stationType")==BunkerStationType.StartRun);
        exit.Interact(); map.TrySelect(definition.TargetSectorId); yield return null;
        var view=Object.FindFirstObjectByType<SurfaceMapView>(); Assert.That(Read<TMP_Text>(view,"details").text,Does.Contain("ACTIVE MISSION").And.Contain("100 GOLD").And.Contain("Investigate False Signal"));
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/Missions");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Missions/mission-map.png"); yield return null;
        Read<Button>(view,"startButton").onClick.Invoke();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name=="MVP"&&!SceneTransitionOverlay.IsTransitioning&&Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized:true });
        var run=RunStateManager.Instance; var config=run.CurrentConfig;
        var runPlayer=Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer; runPlayer.GetComponent<PlayerHealth>().AddMaxHealth(1000000);
        var required=config.Content.GuaranteedEvents.Single();
        var site=ProductionAnomalySite.ActiveSites.Where(s=>!s.IsSpecial&&Read<WorldEvent>(s,"eventPrefab")==required).OrderByDescending(s=>s.SiteSize.x*s.SiteSize.y).First();
        var worldEvent=(FalseSignalEvent)Read<WorldEvent>(site,"activeEvent"); Assert.That(worldEvent.SourcePrefab,Is.SameAs(required));
        runPlayer.transform.position=worldEvent.transform.position; worldEvent.Interact();
        yield return CoreTestSupport.Await(()=>worldEvent.IsStarted);
        var real=Object.FindObjectsByType<FalseSignalPoint>(FindObjectsSortMode.None).First(p=>Read<bool>(p,"isReal"));
        yield return FalseSignalTestSupport.ScanAndActivate(real,runPlayer.transform); Assert.That(worldEvent.IsCompleted,Is.True); Assert.That(missions.GetState(id),Is.EqualTo(MissionState.ObjectiveCompleted));
        var storage=new PlayerPrefsMissionStorage(map.Definition.Id); var provisionalSave=JsonUtility.FromJson<MissionSaveState>(storage.Load()).missions.Single(m=>m.missionId==id);
        Assert.That(provisionalSave.state,Is.EqualTo(MissionState.Active)); Assert.That(provisionalSave.committedObjectives,Is.Empty); Assert.That(missions.Claim(id),Is.False);
        yield return CoreTestSupport.Await(()=>UpgradeManager.Instance.DebugCurrentChoices.Count>0);
        Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0),Is.True); yield return CoreTestSupport.Await(()=>UpgradeManager.Instance.IsRewardQueueIdle);
        // Shorten only idle route traversal; the production guardian and victory confirmation remain real.
        var profile=AssetDatabase.LoadAssetAtPath<StageProfileData>("Assets/_Project/Data/Stages/StageProfiles/StageProfile_10.asset");
        run.SetCurrentSector(new RunSector(RunRoute.FinalSector,profile,config.WorldRule,config.LocalAnomaly));
        var flow=RunFlowController.Instance; flow.InitializeSector(profile); typeof(RunFlowController).GetProperty("IsExitUnlocked").SetValue(flow,true);
        Assert.That(flow.HandleExitReached(),Is.True); yield return CoreTestSupport.Await(()=>flow.FinalBoss!=null&&flow.Phase==RunPhase.FinalBossCombat);
        flow.FinalBoss.TakeDamage(flow.FinalBoss.CurrentHealth*2,flow.FinalBoss.transform.position);
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName&&!SceneTransitionOverlay.IsTransitioning&&Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady:true });
        Assert.That(meta.Missions,Is.SameAs(missions)); Assert.That(missions.GetState(id),Is.EqualTo(MissionState.ReadyToTurnIn));
        var committed=JsonUtility.FromJson<MissionSaveState>(storage.Load()).missions.Single(m=>m.missionId==id); Assert.That(committed.committedObjectives.Count,Is.EqualTo(1));
        provider=Object.FindFirstObjectByType<MissionProvider>(); arrow=provider.transform.Find("PF_InteractionArrow"); Assert.That(arrow.gameObject.activeSelf,Is.True,"ReadyToTurnIn should show arrow."); player=Read<Transform>(Object.FindFirstObjectByType<BunkerPlayerLoadoutController>(),"controlledPlayerRoot");
        player.position=provider.transform.position+new Vector3(0,-1); Physics2D.SyncTransforms(); Assert.That(provider.CanInteract,Is.True,"Provider must work immediately after the production return"); provider.Interact(); panel=Object.FindFirstObjectByType<BunkerMissionPanel>();
        Assert.That(panel,Is.Not.Null);
        Assert.That(Read<TMP_Text>(panel,"body").text,Does.Contain(LocalizationService.Instance.Get("mission.signal.title")));
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/Missions");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Missions/mission-turn-in.png"); yield return null;
        int before=CurrencyManager.Instance.TotalGold; Read<Button>(panel,"actionButton").onClick.Invoke();
        Assert.That(CurrencyManager.Instance.TotalGold-before,Is.EqualTo(definition.Reward.Gold)); Assert.That(missions.GetState(id),Is.EqualTo(MissionState.Completed));
        Assert.That(missions.Claim(id),Is.False); Assert.That(storage.HasClaimReceipt(id),Is.True); Assert.That(arrow.gameObject.activeSelf,Is.True,"Functional operators keep their station arrow after completion.");
        int after=CurrencyManager.Instance.TotalGold;
        var reloaded=new MissionService(missions.Catalog,map.Definition,new PlayerPrefsMissionStorage(map.Definition.Id));
        map.Content.UnregisterSource(missions); typeof(MetaProgressionManager).GetProperty("Missions").SetValue(meta,reloaded); map.Content.RegisterSource(reloaded);
        yield return SceneManager.LoadSceneAsync(RunEndService.BunkerSceneName);
        yield return CoreTestSupport.Await(()=>Object.FindFirstObjectByType<MissionProvider>()!=null);
        Assert.That(reloaded.GetState(id),Is.EqualTo(MissionState.Completed)); Assert.That(reloaded.IsRewardClaimed(id),Is.True); Assert.That(reloaded.Claim(id),Is.False);
        Assert.That(CurrencyManager.Instance.TotalGold,Is.EqualTo(after));
        map.Content.TryGetMarker(definition.TargetSectorId,out marker); Assert.That(marker.Marker.icon,Is.EqualTo("?")); Assert.That(marker.State,Is.EqualTo(SurfaceMarkerState.Revealed),"Underlying unknown record survives the mission overlay");
    }
}

public sealed class RelayInvestigationFlowTests
{
    const string Id = "MISSION_RELAY_TRACE";
    const string StartSceneKey = "Subject42.RelayInvestigation.StartScene";
    const string Output = "Artifacts/GeneratedQA/Missions";
    static T Read<T>(Object target,string field)=>(T)target.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(target);
    static IEnumerator Ready(string scene) => CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == scene &&
        !SceneTransitionOverlay.IsTransitioning && ProductionSceneComposition.Active is { IsReady:true } &&
        (scene != "MVP" || Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized:true }));
    static void Click(Button button)
    {
        Assert.That(button, Is.Not.Null);
        Assert.That(button.isActiveAndEnabled && button.IsInteractable(), Is.True, button.name);
        button.onClick.Invoke();
    }
    [UnityTearDown] public IEnumerator Restore()
    {
        if (Application.isPlaying) { Time.timeScale = 1; yield return new ExitPlayMode(); }
        string prior = SessionState.GetString(StartSceneKey, null);
        if (prior != null) EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(prior) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(prior);
        SessionState.EraseString(StartSceneKey);
        PlayerPrefs.EndSandbox();
    }
    [UnityTest, Timeout(180000)] public IEnumerator D2OperatorRealRelayVictoryAndEvidence()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(EscapeProtocolTests.BunkerPath);
        yield return new EnterPlayMode();
        yield return ExerciseRelayInvestigation();
    }
    // Create captured fixture variables only after Unity reloads the domain.
    static IEnumerator ExerciseRelayInvestigation()
    {
        yield return Ready(RunEndService.BunkerSceneName);
        var meta = MetaProgressionManager.Instance;
        var map = meta.SurfaceMap;
        var missions = meta.Missions;
        var provider = Object.FindFirstObjectByType<MissionProvider>();
        Assert.That(provider, Is.Not.Null);
        Assert.That(provider.GetMission()?.MissionId, Is.Not.EqualTo(Id), "D2 investigation must not be offered while D2 is locked.");
        // Prior to D2, explain the real unlock condition instead of an archived D1 offer.
        provider.Interact(); yield return null;
        var lockedPanel=Object.FindFirstObjectByType<BunkerMissionPanel>();
        Assert.That(lockedPanel,Is.Not.Null);
        var lockedBody=Read<TMP_Text>(lockedPanel,"body");
        var lockedButton=Read<Button>(lockedPanel,"actionButton");
        foreach(var locale in new[]{GameLanguage.Russian,GameLanguage.English})
        {
            LocalizationService.Instance.SetLanguage(locale); yield return null;
            Assert.That(lockedBody.text,Does.Contain(string.Format(LocalizationService.Instance.Get("mission.ui.locked_sector"),"D2")));
            Assert.That(lockedBody.text,Does.Not.Contain("SIGNAL TRACE"));
            lockedBody.ForceMeshUpdate(); Assert.That(lockedBody.isTextOverflowing,Is.False);
        }
        Assert.That(lockedButton.gameObject.activeSelf,Is.False);
        Assert.That(lockedButton.interactable,Is.False);
        lockedButton.onClick.Invoke();
        Assert.That(missions.GetState(Id),Is.EqualTo(MissionState.Available));
        lockedPanel.Hide();
        // Seed the already-tested first victory to concentrate this test on the next expedition.
        Assert.That(map.TrySelect("D1"), Is.True);
        Assert.That(map.TryBuildRunConfig(out var first), Is.True);
        Assert.That(map.CompleteVictory(first, RunEndReason.Victory, true), Is.True);
        Assert.That(provider.GetMission()?.MissionId, Is.EqualTo(Id));
        provider.Interact(); yield return null;
        var panel = Object.FindFirstObjectByType<BunkerMissionPanel>();
        Assert.That(panel, Is.Not.Null);
        var bodyText = Read<TMP_Text>(panel,"body");
        var language = LocalizationService.Instance;
        foreach(var locale in new[]{GameLanguage.Russian,GameLanguage.English})
        {
            language.SetLanguage(locale); yield return null;
            Assert.That(bodyText.text, Does.Contain(language.Get("mission.relay.offer")));
            bodyText.ForceMeshUpdate(); Assert.That(bodyText.isTextOverflowing, Is.False);
        }
        System.IO.Directory.CreateDirectory(Output);
        ScreenCapture.CaptureScreenshot(Output+"/relay-trace-offer.png"); yield return null;
        Click(Read<Button>(panel,"actionButton"));
        Assert.That(missions.GetState(Id), Is.EqualTo(MissionState.Active));
        panel.Hide();
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
        yield return null;
        var graph = Read<RunRouteGraph>(starter,"surfaceGraph");
        var entry = graph.Entries.Single(node => ((SurfaceSectorDefinition)typeof(RouteNode).GetProperty("Expedition", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(node)).Id == "D2");
        var routeButton = GameObject.Find($"Route location {entry.SectorNumber}-{entry.Row+1}").GetComponent<Button>();
        Click(routeButton); yield return null;
        var card = Object.FindFirstObjectByType<SurfaceRouteCard>();
        var title = Read<TMP_Text>(card,"title");
        var badge = Read<TMP_Text>(routeButton.GetComponentInParent<SurfaceRouteNode>(),"duration");
        var difficulty = Read<TMP_Text>(routeButton.GetComponentInParent<SurfaceRouteNode>(),"difficulty");
        foreach(var locale in new[]{GameLanguage.Russian,GameLanguage.English})
        {
            language.SetLanguage(locale); yield return null;
            Assert.That(title.text, Does.Contain(language.Get("mission.relay.route")));
            Assert.That(badge.text, Does.StartWith("D2"));
            Assert.That(difficulty.text, Does.StartWith("! "));
            title.ForceMeshUpdate(); badge.ForceMeshUpdate(); difficulty.ForceMeshUpdate();
            Assert.That(title.isTextOverflowing || title.isTextTruncated || badge.isTextOverflowing || badge.isTextTruncated || difficulty.isTextOverflowing || difficulty.isTextTruncated, Is.False);
        }
        ScreenCapture.CaptureScreenshot(Output+"/relay-trace-map.png"); yield return null;
        Click(Read<Button>(card,"launch")); yield return null;
        var tasks = Object.FindFirstObjectByType<ExpeditionTaskPicker>();
        Assert.That(tasks, Is.Not.Null); CoreTestSupport.ChooseContract(tasks); Click(Read<Button>(tasks,"launchButton"));
        float loadDeadline=Time.realtimeSinceStartup+30f;
        while((SceneManager.GetActiveScene().name!="MVP"||SceneTransitionOverlay.IsTransitioning||RunStateManager.Instance?.CurrentConfig==null||
            Object.FindFirstObjectByType<OrbitalStationRuntime>() is not {IsInitialized:true})&&Time.realtimeSinceStartup<loadDeadline)yield return null;
        var run = RunStateManager.Instance;
        Assert.That(run,Is.Not.Null,"RunState is initialized after the actual route launch.");
        Debug.Log("[Relay trace QA] Run ready");
        var config = run.CurrentConfig;
        Assert.That(config,Is.Not.Null);
        Assert.That(config.SectorId, Is.EqualTo("D2"));
        Assert.That(run.IsDevelopmentRun, Is.False);
        var required = config.Content.GuaranteedEvents.Single();
        Debug.Log("[Relay trace QA] Required event "+required.name);
        var relay = Object.FindObjectsByType<OrbitalRelayEvent>(FindObjectsSortMode.None).FirstOrDefault(e=>e!=null&&e.SourcePrefab==required&&!e.IsCompleted);
        Assert.That(relay, Is.Not.Null);
        Debug.Log("[Relay trace QA] Event found");
        var spawner = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(spawner,Is.Not.Null);
        var player = spawner.SpawnedPlayer;
        Assert.That(player,Is.Not.Null);
        var playerHealth = player.GetComponent<PlayerHealth>();
        Assert.That(playerHealth,Is.Not.Null);
        playerHealth.DebugInvulnerable = true;
        var enemies=Object.FindFirstObjectByType<EnemySpawner>();
        Assert.That(enemies,Is.Not.Null);
        enemies.StopSpawning();
        var station = spawner.Station;
        Assert.That(station, Is.Not.Null, "CharacterSpawner must expose the actual initialized station.");
        var rig = station.Rig;
        Assert.That(rig, Is.Not.Null, "The D2 route must use the directed rig.");
        Assert.That(rig.Build, Is.Not.Null);
        var weapon = rig.Build.Items.FirstOrDefault(w=>w.IsWeapon);
        Assert.That(weapon, Is.Not.Null, "Fresh profile has a starter weapon.");
        var body = player.GetComponent<Rigidbody2D>();
        Assert.That(body, Is.Not.Null);
        Debug.Log("[Relay trace QA] Station and start weapon ready.");
        void Move(Vector2 point) { body.position=point; body.transform.position=point; body.linearVelocity=Vector2.zero; Physics2D.SyncTransforms(); }
        var start = Read<CircleCollider2D>(relay,"startArea");
        Assert.That(start, Is.Not.Null);
        Move(start.transform.TransformPoint(start.offset));
        yield return CoreTestSupport.Await(()=>relay.CanInteract);
        OrbitalRelayResult? result = null;
        relay.Finished += value=>result=value;
        relay.Interact(); Assert.That(relay.IsStarted, Is.True);
        float deadline=Time.realtimeSinceStartup+30f;
        while(relay!=null && relay.Snapshot.Phase==OrbitalRelayPhase.Stabilization && Time.realtimeSinceStartup<deadline)
        {
            Assert.That(relay.ActiveNode.TryGetContactCircle(out var node,out _), Is.True);
            Move(node); yield return null;
        }
        Assert.That(relay.Snapshot.StabilizationActivations, Is.EqualTo(relay.RequiredActivations));
        yield return CoreTestSupport.Await(()=>result.HasValue);
        Assert.That(result.Value.Success, Is.True);
        Assert.That(missions.GetState(Id), Is.EqualTo(MissionState.ObjectiveCompleted));
        Assert.That(missions.Claim(Id), Is.False);
        if(UpgradeManager.Instance.IsChoosingUpgrade) Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0),Is.True);
        yield return CoreTestSupport.Await(()=>UpgradeManager.Instance.IsRewardQueueIdle);
        // Accelerate the five ordinary timers, but leave through the actual exit and route selection.
        for(int sector=1;sector<=RunRoute.FinalSector;sector++)
        {
            Assert.That(run.CurrentSector.SectorNumber, Is.EqualTo(sector));
            Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable=true;
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            yield return CoreTestSupport.LeaveSectorViaExit();
            if(sector==RunRoute.FinalSector)break;
            var choices=Object.FindFirstObjectByType<LevelChoiceManager>();
            yield return CoreTestSupport.Await(()=>choices.IsChoosing);
            Assert.That(choices.DebugSelectFirstRule(),Is.True);
            yield return CoreTestSupport.Await(()=>!SceneTransitionOverlay.IsTransitioning&&run.CurrentSector.SectorNumber==sector+1&&RunFlowController.Instance is {Phase:RunPhase.NormalSector});
        }
        var flow=RunFlowController.Instance;
        yield return CoreTestSupport.Await(()=>flow.FinalBoss!=null&&flow.Phase==RunPhase.FinalBossCombat);
        flow.FinalBoss.TakeDamage(flow.FinalBoss.CurrentHealth*2,flow.FinalBoss.transform.position);
        yield return Ready(RunEndService.BunkerSceneName);
        Assert.That(missions.GetState(Id), Is.EqualTo(MissionState.ReadyToTurnIn));
        provider=Object.FindFirstObjectByType<MissionProvider>(); provider.Interact(); yield return null;
        panel=Object.FindFirstObjectByType<BunkerMissionPanel>(); bodyText=Read<TMP_Text>(panel,"body");
        foreach(var locale in new[]{GameLanguage.Russian,GameLanguage.English})
        {
            language.SetLanguage(locale); yield return null;
            Assert.That(bodyText.text, Does.Contain(language.Get("mission.relay.complete")));
            bodyText.ForceMeshUpdate(); Assert.That(bodyText.isTextOverflowing || bodyText.isTextTruncated, Is.False);
            var actionLabel = Read<Button>(panel,"actionButton").GetComponentInChildren<TMP_Text>();
            actionLabel.ForceMeshUpdate(); Assert.That(actionLabel.isTextOverflowing || actionLabel.isTextTruncated, Is.False);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Output+"/relay-trace-evidence-"+locale+".png"); yield return null;
        }
        ScreenCapture.CaptureScreenshot(Output+"/relay-trace-evidence.png"); yield return null;
        int before=CurrencyManager.Instance.TotalGold;
        Click(Read<Button>(panel,"actionButton"));
        Assert.That(CurrencyManager.Instance.TotalGold-before, Is.EqualTo(missions.Find(Id).Reward.Gold));
        Assert.That(missions.GetState(Id), Is.EqualTo(MissionState.Completed));
        var reloaded = new MissionService(missions.Catalog,map.Definition,new PlayerPrefsMissionStorage(map.Definition.Id));
        Assert.That(reloaded.GetState(Id), Is.EqualTo(MissionState.Completed));
        Assert.That(reloaded.Claim(Id), Is.False);
    }
}

#endif
