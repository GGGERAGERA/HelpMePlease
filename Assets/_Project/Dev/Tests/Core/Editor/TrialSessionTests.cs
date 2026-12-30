#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using System.Collections;
using System.Linq;
using Subject42.Combat.Telekinetic;

public sealed class TrialSessionTests
{
    [Test] public void PhysicalEntryStartsOnceAndRequiresExitBeforeRestart()
    {
        var entry = new TrialEntryState();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Ready));
        Assert.That(entry.Advance(10f), Is.False);
        entry.Enter();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Countdown));
        Assert.That(entry.Remaining, Is.EqualTo(3f));
        Assert.That(entry.Advance(2f), Is.False);
        entry.Enter(); // An additional player collider must not restart the countdown.
        Assert.That(entry.Remaining, Is.EqualTo(1f));
        foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            Assert.That(entry.Advance(invalid), Is.False);
        Assert.That(entry.Remaining, Is.EqualTo(1f));
        Assert.That(entry.Advance(1f), Is.True);
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Running));
        Assert.That(entry.Advance(10f), Is.False);
        entry.Finish();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.AwaitExit));
        entry.Enter();
        Assert.That(entry.Advance(10f), Is.False);
        entry.Leave();
        entry.Enter();
        Assert.That(entry.Advance(3f), Is.True);
    }

    [Test] public void PhysicalEntryCancelsCountdownAndRestoresAfterExit()
    {
        var entry = new TrialEntryState();
        entry.Enter();
        entry.Advance(2.9f);
        entry.Leave();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Ready));
        Assert.That(entry.Advance(10f), Is.False);
        entry.Enter();
        Assert.That(entry.Remaining, Is.EqualTo(3f));
        Assert.That(entry.Advance(3f), Is.True);
        entry.Leave();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Running));
        entry.Finish();
        Assert.That(entry.Phase, Is.EqualTo(TrialEntryPhase.Ready));
    }

    [UnityTest] public IEnumerator RangeExitAndDeathCloseOnceWithoutRewards()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseLocalEnding();
        yield return new ExitPlayMode();
    }

    private static IEnumerator ExerciseLocalEnding()
    {
        var run = RunStateManager.EnsureExists();
        var wallet = CurrencyManager.Instance;
        int gold = wallet.TotalGold, cores = wallet.TotalCores;
        var actor = PlayerRuntimeReference.CachedPlayer;
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var character = AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset");
        var stage = AssetDatabase.LoadAssetAtPath<StageProfileData>("Assets/_Project/Data/Stages/StageProfiles/StageProfile_01.asset");
        var rule = AssetDatabase.LoadAssetAtPath<WorldRuleData>("Assets/_Project/Data/World/Rules/WorldRule_None.asset");
        var anomaly = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset");
        foreach (var reason in new[] { RunEndReason.PlayerDied, RunEndReason.ReturnedToBunker })
        {
            run.BeginFiringRange(character, stage, rule, anomaly);
            var owner = new GameObject("Local trial ending fixture").AddComponent<RunEndService>();
            RunSummary result = null;
            int callbacks = 0;
            owner.ConfigureLocalTrial(summary => { result = summary; callbacks++; });
            if (reason == RunEndReason.PlayerDied) owner.EndRunAfterDeath();
            else owner.ReturnToBunker();
            Assert.That(callbacks, Is.EqualTo(1), "An in-place trial must settle without invoking the scene transition.");
            Assert.That(result, Is.Null);
            Assert.That(run.IsFiringRange, Is.False);
            Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False);
            Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
            Assert.That(actor != null, Is.True);
            Assert.That(wallet.TotalCores, Is.EqualTo(cores));
            Assert.That(wallet.TotalGold, Is.EqualTo(gold));
            owner.ReturnToBunker();
            Assert.That(callbacks, Is.EqualTo(1));
            Object.Destroy(owner.gameObject);
            yield return null;
            yield return null;
        }
    }

    [UnityTest, Timeout(120000)] public IEnumerator PhysicalRoomUsesSharedCombatInSameBunker()
    {
        BunkerDebugTools.SetGameView1600();
        SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
            "Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExercisePhysicalRoom();
        yield return new ExitPlayMode();
    }

    private static IEnumerator CaptureRange(string step)
    {
        yield return null;
        yield return null;
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA");
        string path = "Artifacts/GeneratedQA/range42-" + step + "-" + System.Guid.NewGuid().ToString("N") + ".png";
        ScreenCapture.CaptureScreenshot(path);
        yield return CoreTestSupport.Await(() => System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 1000);
        Debug.Log("[Range42] " + path);
    }

    private static IEnumerator MergeOnBoard(TelekineticRig rig, TelekineticItem target, TelekineticItem donor)
    {
        // Drive the same reserve-to-board drop and confirmation handlers as the constructor.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var type = typeof(TelekineticRig);
        var begin = type.GetMethod("BeginHold", flags);
        var drop = type.GetMethod("FinishHold", flags);
        var confirm = type.GetMethod("ResolveWeaponMerge", flags);
        var pending = type.GetField("mergeKeep", flags);
        int level = target.Level;
        int count = rig.Build.Reserve.Count;
        void Offer()
        {
            begin.Invoke(rig, new object[] { donor, donor.Position, true, Vector2.zero });
            drop.Invoke(rig, new object[] { Vector2.right * 100f, target.Position, true });
            Assert.That(pending.GetValue(rig), Is.SameAs(target));
            Assert.That(target.Level, Is.EqualTo(level));
            Assert.That(rig.Build.Reserve.Contains(donor), Is.True);
        }
        Offer();
        Assert.That(confirm.Invoke(rig, new object[] { false }), Is.False);
        Assert.That(pending.GetValue(rig), Is.Null);
        Assert.That(rig.Build.Reserve.Count, Is.EqualTo(count));
        Offer();
        if (level == 2) yield return CaptureRange(target.Kind.ToString());
        Assert.That(confirm.Invoke(rig, new object[] { true }), Is.True);
        Assert.That(pending.GetValue(rig), Is.Null);
        Assert.That(target.Level, Is.EqualTo(level + 1));
        Assert.That(rig.Build.At(target.Position), Is.SameAs(target));
        Assert.That(rig.Build.Reserve.Contains(donor), Is.False);
        Assert.That(rig.Build.Reserve.Count, Is.EqualTo(count - 1));
        Assert.That(rig.Build.ValidateInventory(), Is.True);
        Debug.Log($"[Range42] {target.Kind} {level} + {level} -> {target.Level}, cancel and confirm passed.");
    }

    private static IEnumerator ExercisePhysicalRoom()
    {
        var room = Object.FindFirstObjectByType<BunkerTrialRoom>();
        Assert.That(room != null, Is.True, "A physical trial room must be authored in MainMenu.");
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var actor = PlayerRuntimeReference.CachedPlayer;
        var wallet = CurrencyManager.Instance;
        int gold = wallet.TotalGold, cores = wallet.TotalCores;
        int best = TrialProgression.BestSeconds;
        string mask = PermanentGridProgression.ReadMask();
        var body = actor.GetComponent<Rigidbody2D>();
        var route = new[] { new Vector2(-17,0), new Vector2(-23,0), new Vector2(-32,-5), new Vector2(-32,-14) };
        var gate = Object.FindObjectsByType<BunkerGateVisual>(FindObjectsSortMode.None).Single(g => g.name == "Door_Football");
        body.constraints = RigidbodyConstraints2D.FreezeAll;
        actor.transform.position = new Vector2(-17, 0); body.position = new Vector2(-17, 0); Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(() => gate.IsOpen);
        var filter = new ContactFilter2D { useTriggers = false, useLayerMask = false };
        var hits = new RaycastHit2D[32];
        for (int i = 1; i < route.Length; i++)
        {
            var delta = route[i] - route[i-1];
            int count = Physics2D.CircleCast(route[i-1], .3f, delta.normalized, filter, hits, delta.magnitude);
            Assert.That(hits.Take(count).Where(hit => hit.rigidbody != body).Select(hit => hit.collider.name), Is.Empty, "Arcade passage must remain open.");
        }
        int entryHits = Physics2D.CircleCast(new Vector2(-35,0), .3f, Vector2.up, filter, hits, 6f);
        Assert.That(hits.Take(entryHits).Where(hit=>hit.rigidbody!=body).Select(hit=>hit.collider.name), Is.Empty, "Player can walk through the actual entrance, not just teleport inside.");
        actor.transform.position = new Vector3(-35, 0, actor.transform.position.z); body.position = new Vector2(-35, 0); Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Ready));
        Assert.That(RunStateManager.Instance.IsFiringRange, Is.False);
        var threshold = new Vector2(-35, 5.6f);
        actor.transform.position = threshold; body.position = threshold; Physics2D.SyncTransforms(); yield return null; yield return null;
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        Assert.That(RunStateManager.Instance.IsFiringRange, Is.True);
        Debug.Log("[Range42] Player and targets ready");
        var rangeHints = RunStateManager.Instance.LocalTrialRuntimeRoot.GetComponentsInChildren<ControlOnboarding>(true);
        Assert.That(rangeHints, Is.Not.Empty);
        Assert.That(rangeHints.Any(hint => hint.isActiveAndEnabled), Is.False,
            "Practice inputs must not complete persistent onboarding steps.");
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False);
        Assert.That(actor.activeInHierarchy, Is.False);
        Assert.That(PlayerRuntimeReference.CachedPlayer != actor, Is.True);
        var spawner = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(spawner.Station.IsInitialized, Is.True);
        Assert.That(Object.FindFirstObjectByType<UpgradeManager>(), Is.Not.Null);
        Assert.That(Object.FindFirstObjectByType<HUDManager>(), Is.Not.Null);
        Assert.That(RunStateManager.Instance.RouteGraph, Is.Null);
        var station = spawner.Station;
        var build = station.Rig.Build;
        Assert.That(build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
        Assert.That(build.Reserve.Count(i => i.Kind == TelekineticPart.Pistol), Is.EqualTo(3));
        Assert.That(build.Reserve.Any(i => i.Kind == TelekineticPart.DMG), Is.True);
        Assert.That(build.Reserve.Any(i => i.Kind == TelekineticPart.Sniper), Is.False);
        Assert.That(build.Reserve.Any(i => (int)i.Kind == 18), Is.False);
        Assert.That(build.Reserve.Where(i => i.IsModule).All(i => build.CanFitFootprint(i.Kind)), Is.True);
        Assert.That(Vector2.Distance(station.Owner.Transform.position, room.EntryCenter), Is.LessThan(.5f));
        station.TestRigAimWorld = room.EntryCenter + Vector2.up * 3;
        yield return CoreTestSupport.Await(() => room.DamageDealt > 0);
        Debug.Log("[Range42] Hit confirmed");
        yield return CaptureRange("targets");
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        var gun = build.Items.Single();
        var stock = build.Reserve.Where(item => item.Kind == TelekineticPart.Pistol).ToArray();
        yield return MergeOnBoard(station.Rig, gun, stock[0]);
        Assert.That(station.Rig.Merge(stock[1], stock[2]), Is.True);
        yield return MergeOnBoard(station.Rig, gun, stock[1]);
        Assert.That(gun.Level, Is.EqualTo(3));
        var mods = build.Reserve.Where(item => item.Kind == TelekineticPart.DMG).ToArray();
        Assert.That(mods.Length, Is.EqualTo(4));
        var slot = new Vector2Int(1, -1);
        Assert.That(station.Rig.Place(TelekineticPart.DMG, slot, 3), Is.True);
        var damage = build.At(slot);
        var donors = mods.Where(item => item != damage).ToArray();
        yield return MergeOnBoard(station.Rig, damage, donors[0]);
        Assert.That(station.Rig.DamageFactor(gun), Is.EqualTo(1.9f).Within(.001f));
        Assert.That(station.Rig.Merge(donors[1], donors[2]), Is.True);
        yield return MergeOnBoard(station.Rig, damage, donors[1]);
        Assert.That(station.Rig.DamageFactor(gun), Is.EqualTo(2.6f).Within(.001f));
        station.Interaction.CloseConstructor();
        var previousDamage = room.DamageDealt;
        yield return CoreTestSupport.Await(() => room.DamageDealt > previousDamage);
        room.ResetLoadout();
        Assert.That(build.Reserve.Count(i => i.Kind == TelekineticPart.DMG && i.Level == 1), Is.EqualTo(4));
        Assert.That(build.Items.Single().Level, Is.EqualTo(1));
        Assert.That(build.Reserve.Count(i => i.Kind == TelekineticPart.Pistol), Is.EqualTo(3));
        Assert.That(room.DamageDealt, Is.Zero);
        Assert.That(RunFlowController.Instance.SectorElapsedTime, Is.Zero);
        room.LeaveRange();
        yield return CoreTestSupport.Await(() => room.EntryPhase == TrialEntryPhase.AwaitExit && actor.activeInHierarchy);
        yield return null;
        Assert.That(TrialProgression.BestSeconds, Is.EqualTo(best));
        Assert.That(PermanentGridProgression.ReadMask(), Is.EqualTo(mask));
        Assert.That(RunStateManager.Instance.TryConsumeLastRunSummary(out _), Is.False);
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
        Assert.That(PlayerRuntimeReference.CachedPlayer, Is.SameAs(actor));
        Assert.That(Vector2.Distance(actor.transform.position, threshold), Is.LessThan(.5f));
        Assert.That(RunStateManager.Instance.IsFiringRange, Is.False);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
        Assert.That(Object.FindFirstObjectByType<CharacterSpawner>(), Is.Null);
        Assert.That(Object.FindFirstObjectByType<UpgradeManager>(), Is.Null);
        actor.transform.position = new Vector2(-35, 0); body.position = new Vector2(-35, 0); Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Ready), "Exit resets room");

        // A later visit reads the sandbox's updated unlocks and starts with a fresh inventory.
        PlayerPrefs.SetInt("BunkerStationLevel_Weapon", 3);
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        actor.transform.position = threshold;
        body.position = threshold;
        Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        var next = Object.FindFirstObjectByType<CharacterSpawner>().Station.Rig.Build;
        Assert.That(next.Items.Single().Level, Is.EqualTo(1));
        Assert.That(next.Reserve.Count(i => i.Kind == TelekineticPart.Sniper), Is.EqualTo(4));
        Assert.That(next.Reserve.Count(i => i.Kind == TelekineticPart.Shotgun), Is.EqualTo(4));
        Assert.That(next.Reserve.Any(i => (int)i.Kind == 18), Is.False);
        Assert.That(next.Reserve.Where(i => i.IsModule).Select(i => i.Kind).Distinct().Count(), Is.EqualTo(9));
        Assert.That(next.ValidateInventory(), Is.True);
        room.LeaveRange();
        yield return CoreTestSupport.Await(() => actor.activeInHierarchy && !RunStateManager.Instance.IsFiringRange);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
    }

    [UnityTest] public IEnumerator RangePreservesPermanentFieldAndPendingSurfaceBonus()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseTrialBoundary();
        yield return new ExitPlayMode();
    }

    private const string StartSceneKey = "TrialSessionTests.StartScene";

    [UnityTearDown] public IEnumerator CleanupSandbox()
    {
        if (Application.isPlaying) { Time.timeScale = 1f; GameplayRandom.End(); yield return new ExitPlayMode(); }
        if (PlayerPrefs.IsSandboxActive) PlayerPrefs.EndSandbox();
        string previous = SessionState.GetString(StartSceneKey, "inactive");
        if (previous == "inactive") yield break;
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
        SessionState.EraseString(StartSceneKey);
    }

    private static IEnumerator ExerciseTrialBoundary()
    {
        var run = RunStateManager.EnsureExists();
        var wallet = CurrencyManager.Instance;
        Assert.That(wallet, Is.Not.Null);
        var character = AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset");
        var stage = AssetDatabase.LoadAssetAtPath<StageProfileData>("Assets/_Project/Data/Stages/StageProfiles/StageProfile_01.asset");
        var rule = AssetDatabase.LoadAssetAtPath<WorldRuleData>("Assets/_Project/Data/World/Rules/WorldRule_None.asset");
        var anomaly = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset");
        Assert.That(character != null && stage != null && rule != null && anomaly != null, Is.True);
        int gold = wallet.TotalGold, cores = wallet.TotalCores;
        PlayerPrefs.SetInt(TrialProgression.BestKey, 37);
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", (int)OrbitalSlotSymbol.Gun);
        int finishes = 0, content = 0;
        System.Action<RunConfig,RunEndReason,bool> onFinish = (_,__,___) => finishes++;
        System.Action<RunConfig,int,WorldEvent,string> onContent = (_,__,___,____) => content++;
        RunStateManager.RunFinished += onFinish; RunStateManager.ContentEventCompleted += onContent;
        try
        {
            run.BeginFiringRange(character, stage, rule, anomaly);
            Assert.That(run.IsFiringRange, Is.True);
            Assert.That(run.SuppressPersistentProgress, Is.True);
            Assert.That(run.IsDevelopmentRun, Is.False);
            Assert.That(run.OrbitalStationState.UsesTelekineticRig, Is.True);
            Assert.That(run.OrbitalStationState.Telekinetic.HasPermanentField, Is.True);
            Assert.That(run.Expedition, Is.Null);
            Assert.That(run.RouteGraph, Is.Null);
            Assert.That(TutorialController.IsTutorialSector, Is.False);
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.Gun));
            Assert.That(run.CanRetryCurrentRun, Is.False);
            Assert.That(run.RestartRun(RunEndReason.ReturnedToBunker, run.RunId), Is.False);
            Assert.That(run.IsFiringRange, Is.True);
            Assert.That(run.GetCurrentGoldReward(RunEndReason.PlayerDied), Is.Zero);
            run.ReportCompletedEvent(null,"fake");
            Assert.That(run.EndRun(RunEndReason.PlayerDied), Is.Null);
            Assert.That(run.EndRun(RunEndReason.PlayerDied), Is.Null);
            Assert.That(wallet.TotalGold, Is.EqualTo(gold));
            Assert.That(wallet.TotalCores, Is.EqualTo(cores));
            Assert.That(finishes, Is.Zero); Assert.That(content, Is.Zero);
            Assert.That(run.IsFiringRange, Is.False);
            run.BeginFiringRange(character, stage, rule, anomaly);
            Assert.That(run.EndRun(RunEndReason.ReturnedToBunker), Is.Null);
            Assert.That(TrialProgression.BestSeconds, Is.EqualTo(37));
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.Gun));
            run.BeginNewRun(character, null, stage, rule, anomaly);
            Assert.That(run.IsFiringRange, Is.False);
            Assert.That(run.SuppressPersistentProgress, Is.False);
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None));
            run.EndRun(RunEndReason.ReturnedToBunker);
            Assert.That(finishes, Is.EqualTo(1));
        }
        finally { RunStateManager.RunFinished -= onFinish; RunStateManager.ContentEventCompleted -= onContent; }
        yield break;
    }
}
#endif
