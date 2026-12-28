#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEditor;
using UnityEngine.TestTools;
using System.Collections;
using System.Linq;
using TMPro;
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

    [UnityTest] public IEnumerator LocalTrialEndsInSameBunkerAndSettlesOnce()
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
        foreach (var reason in new[] { RunEndReason.PlayerDied, RunEndReason.ReturnedToBunker, RunEndReason.TrialCompleted })
        {
            run.BeginTrialRun(character, stage, rule, anomaly);
            run.Trial.Advance(reason == RunEndReason.TrialCompleted ? 90 : 37);
            var owner = new GameObject("Local trial ending fixture").AddComponent<RunEndService>();
            RunSummary result = null;
            int callbacks = 0;
            owner.ConfigureLocalTrial(summary => { result = summary; callbacks++; });
            if (reason == RunEndReason.PlayerDied) owner.EndRunAfterDeath();
            else if (reason == RunEndReason.TrialCompleted) owner.CompleteTrial();
            else owner.ReturnToBunker();
            Assert.That(callbacks, Is.EqualTo(1), "An in-place trial must settle without invoking the scene transition.");
            Assert.That(result.EndReason, Is.EqualTo(reason));
            Assert.That(run.IsTrialRun, Is.False);
            Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False);
            Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
            Assert.That(actor != null, Is.True);
            Assert.That(wallet.TotalCores, Is.EqualTo(cores));
            Assert.That(wallet.TotalGold, Is.EqualTo(gold + (reason == RunEndReason.TrialCompleted ? 30 : 10)));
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
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExercisePhysicalRoom();
        yield return new ExitPlayMode();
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
        Assert.That(RunStateManager.Instance.IsTrialRun, Is.False);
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
        Assert.That(Vector2.Distance(station.Owner.Transform.position, room.EntryCenter), Is.LessThan(.5f));
        station.TestRigAimWorld = room.EntryCenter + Vector2.up * 3;
        yield return CoreTestSupport.Await(() => room.DamageDealt > 0);
        Debug.Log("[Range42] Hit confirmed");
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA");
        string path = "Artifacts/GeneratedQA/range42-" + System.Guid.NewGuid().ToString("N") + ".png";
        ScreenCapture.CaptureScreenshot(path);
        yield return CoreTestSupport.Await(() => System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 1000);
        Debug.Log("[Range42] " + path);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        var gun = build.Items.Single();
        var stock = build.Reserve.Where(item => item.Kind == TelekineticPart.Pistol).ToArray();
        Assert.That(station.Rig.Merge(gun, stock[0]), Is.True);
        Assert.That(station.Rig.Merge(stock[1], stock[2]), Is.True);
        Assert.That(station.Rig.Merge(gun, stock[1]), Is.True);
        Assert.That(gun.Level, Is.EqualTo(3));
        var mods = build.Reserve.Where(item => item.Kind == TelekineticPart.DMG).ToArray();
        Assert.That(mods.Length, Is.EqualTo(4));
        var slot = new Vector2Int(1, -1);
        Assert.That(station.Rig.Place(TelekineticPart.DMG, slot, 3), Is.True);
        var damage = build.At(slot);
        var donors = mods.Where(item => item != damage).ToArray();
        Assert.That(station.Rig.Merge(damage, donors[0]), Is.True);
        Assert.That(station.Rig.DamageFactor(gun), Is.EqualTo(1.9f).Within(.001f));
        Assert.That(station.Rig.Merge(donors[1], donors[2]), Is.True);
        Assert.That(station.Rig.Merge(damage, donors[1]), Is.True);
        Assert.That(station.Rig.DamageFactor(gun), Is.EqualTo(2.6f).Within(.001f));
        station.Interaction.CloseConstructor();
        var previousDamage = room.DamageDealt;
        yield return CoreTestSupport.Await(() => room.DamageDealt > previousDamage);
        room.ResetLoadout();
        Assert.That(build.Reserve.Count(i => i.Kind == TelekineticPart.DMG && i.Level == 1), Is.EqualTo(4));
        Assert.That(build.Items.Single().Level, Is.EqualTo(1));
        Assert.That(build.Reserve.Count(i => i.Kind == TelekineticPart.Pistol), Is.EqualTo(3));
        Assert.That(room.DamageDealt, Is.Zero);
        Assert.That(RunStateManager.Instance.Trial.Elapsed, Is.Zero);
        room.LeaveRange();
        yield return CoreTestSupport.Await(() => room.EntryPhase == TrialEntryPhase.AwaitExit && actor.activeInHierarchy);
        yield return null;
        Assert.That(TrialProgression.BestSeconds, Is.EqualTo(best));
        Assert.That(PermanentGridProgression.ReadMask(), Is.EqualTo(mask));
        Assert.That(RunStateManager.Instance.TryConsumeLastRunSummary(out _), Is.False);
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
        Assert.That(PlayerRuntimeReference.CachedPlayer, Is.SameAs(actor));
        Assert.That(Vector2.Distance(actor.transform.position, threshold), Is.LessThan(.5f));
        Assert.That(RunStateManager.Instance.IsTrialRun, Is.False);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
        Assert.That(Object.FindFirstObjectByType<CharacterSpawner>(), Is.Null);
        Assert.That(Object.FindFirstObjectByType<UpgradeManager>(), Is.Null);
        actor.transform.position = new Vector2(-35, 0); body.position = new Vector2(-35, 0); Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Ready), "Exit resets room");

        // A later visit reads the sandbox's updated unlocks and starts with a fresh inventory.
        PlayerPrefs.SetInt("BunkerStationLevel_Weapon", 3);
        actor.transform.position = threshold;
        body.position = threshold;
        Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        var next = Object.FindFirstObjectByType<CharacterSpawner>().Station.Rig.Build;
        Assert.That(next.Items.Single().Level, Is.EqualTo(1));
        Assert.That(next.Reserve.Count(i => i.Kind == TelekineticPart.Sniper), Is.EqualTo(4));
        Assert.That(next.Reserve.Count(i => i.Kind == TelekineticPart.Shotgun), Is.EqualTo(4));
        Assert.That(next.Reserve.Any(i => i.Kind == TelekineticPart.Link), Is.True);
        Assert.That(next.ValidateInventory(), Is.True);
        room.LeaveRange();
        yield return CoreTestSupport.Await(() => actor.activeInHierarchy && !RunStateManager.Instance.IsFiringRange);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
    }

    [UnityTest] public IEnumerator TrialRunUsesPermanentFieldWithoutSurfaceProgress()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseTrialBoundary();
        yield return new ExitPlayMode();
    }

    [UnityTearDown] public IEnumerator CleanupSandbox()
    {
        if (Application.isPlaying) { Time.timeScale = 1f; GameplayRandom.End(); yield return new ExitPlayMode(); }
        if (PlayerPrefs.IsSandboxActive) PlayerPrefs.EndSandbox();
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
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", (int)OrbitalSlotSymbol.Gun);
        int finishes = 0, content = 0;
        System.Action<RunConfig,RunEndReason,bool> onFinish = (_,__,___) => finishes++;
        System.Action<RunConfig,int,WorldEvent,string> onContent = (_,__,___,____) => content++;
        RunStateManager.RunFinished += onFinish; RunStateManager.ContentEventCompleted += onContent;
        try
        {
            run.BeginTrialRun(character, stage, rule, anomaly);
            Assert.That(run.IsTrialRun, Is.True);
            Assert.That(run.SuppressPersistentProgress, Is.True);
            Assert.That(run.IsDevelopmentRun, Is.False);
            Assert.That(run.OrbitalStationState.UsesTelekineticRig, Is.True);
            Assert.That(run.OrbitalStationState.Telekinetic.HasPermanentField, Is.True);
            Assert.That(run.Expedition, Is.Null);
            Assert.That(run.RouteGraph, Is.Null);
            Assert.That(TutorialController.IsTutorialSector, Is.False);
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.Gun));
            run.Trial.Advance(37);
            run.ReportCompletedEvent(null,"fake");
            var summary = run.EndRun(RunEndReason.PlayerDied);
            Assert.That(summary.GoldEarned, Is.EqualTo(10));
            Assert.That(summary.RunTime, Is.EqualTo(37));
            Assert.That(wallet.TotalGold, Is.EqualTo(gold + 10));
            Assert.That(wallet.TotalCores, Is.EqualTo(cores));
            Assert.That(finishes, Is.Zero); Assert.That(content, Is.Zero);
            Assert.That(run.EndRun(RunEndReason.PlayerDied), Is.SameAs(summary));
            Assert.That(wallet.TotalGold, Is.EqualTo(gold + 10));
            Assert.That(run.Trial, Is.Null);
            run.BeginTrialRun(character, stage, rule, anomaly); run.Trial.Advance(70);
            Assert.That(run.EndRun(RunEndReason.ReturnedToBunker).GoldEarned, Is.Zero);
            Assert.That(TrialProgression.BestSeconds, Is.EqualTo(37));
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.Gun));
            run.BeginNewRun(character, null, stage, rule, anomaly);
            Assert.That(run.IsTrialRun, Is.False);
            Assert.That(run.SuppressPersistentProgress, Is.False);
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None));
            run.EndRun(RunEndReason.ReturnedToBunker);
            Assert.That(finishes, Is.EqualTo(1));
        }
        finally { RunStateManager.RunFinished -= onFinish; RunStateManager.ContentEventCompleted -= onContent; }
        yield break;
    }

    [Test] public void WavesAndFinishRespectElapsedTimeAndLatchOnce()
    {
        var trial = new TrialSession();
        trial.Advance(29.5f);
        Assert.That(trial.Elapsed, Is.EqualTo(29.5f));
        Assert.That(trial.Wave, Is.Zero);
        trial.Advance(.5f);
        Assert.That(trial.Wave, Is.EqualTo(1));
        trial.Advance(0f); // paused clock cannot advance
        Assert.That(trial.Elapsed, Is.EqualTo(30f));
        trial.Advance(30);
        Assert.That(trial.Wave, Is.EqualTo(2));
        trial.Advance(100);
        Assert.That(trial.Elapsed, Is.EqualTo(90));
        Assert.That(trial.Result?.Reason, Is.EqualTo(TrialEndReason.Completed));
        Assert.That(trial.Finish(TrialEndReason.Died).Reason, Is.EqualTo(TrialEndReason.Completed));
        Assert.That(trial.Result?.SurvivedSeconds, Is.EqualTo(90));
    }

    [Test] public void DeathPaysOnlyNewMilestonesAndCancelCannotFarmWallet()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        var root = new GameObject("Trial wallet fixture");
        try
        {
            var wallet = root.AddComponent<CurrencyManager>();
            wallet.AddGoldExact(50);
            TrialResult Finish(int seconds, TrialEndReason reason)
            { var trial = new TrialSession(); trial.Advance(seconds); return trial.Finish(reason); }
            var first = Finish(37, TrialEndReason.Died);
            Assert.That(TrialProgression.TrySettle(first, wallet, out var paid), Is.True);
            Assert.That(paid.Gold, Is.EqualTo(10)); Assert.That(paid.BestSeconds, Is.EqualTo(37));
            Assert.That(wallet.TotalGold, Is.EqualTo(60)); Assert.That(PlayerPrefs.GetInt("TOTAL_GOLD"), Is.EqualTo(60));
            Assert.That(TrialProgression.TrySettle(first, wallet, out var repeat), Is.True);
            Assert.That(repeat.Gold, Is.Zero); Assert.That(repeat.NewRecord, Is.False);
            Assert.That(TrialProgression.TrySettle(Finish(89,TrialEndReason.Cancelled), wallet, out var cancel), Is.True);
            Assert.That(cancel.Gold, Is.Zero); Assert.That(TrialProgression.BestSeconds, Is.EqualTo(37));
            Assert.That(TrialProgression.TrySettle(Finish(65,TrialEndReason.Died), wallet, out var next), Is.True);
            Assert.That(next.Gold, Is.EqualTo(10));
            Assert.That(TrialProgression.TrySettle(Finish(90,TrialEndReason.Completed), wallet, out var full), Is.True);
            Assert.That(full.Gold, Is.EqualTo(10)); Assert.That(wallet.TotalGold, Is.EqualTo(80));
            Assert.That(PlayerPrefs.GetInt(TrialProgression.BestKey), Is.EqualTo(90));
            Assert.That(TrialProgression.TrySettle(Finish(90,TrialEndReason.Completed), wallet, out var replay), Is.True);
            Assert.That(replay.Gold, Is.Zero); Assert.That(wallet.TotalGold, Is.EqualTo(80));
            Assert.That(wallet.TotalCores, Is.Zero);
        }
        finally { Object.DestroyImmediate(root); PlayerPrefs.EndSandbox(); }
    }

    [Test] public void OverflowDoesNotCommitBestTimeWithoutItsGold()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        var root = new GameObject("Trial overflow fixture");
        try
        {
            var wallet = root.AddComponent<CurrencyManager>(); wallet.AddGoldExact(int.MaxValue);
            var trial = new TrialSession(); trial.Advance(35); var result = trial.Finish(TrialEndReason.Died);
            Assert.That(TrialProgression.TrySettle(result,wallet,out _), Is.False);
            Assert.That(TrialProgression.BestSeconds, Is.Zero);
            Assert.That(wallet.TryChangeGoldExact(-100,()=>{}), Is.True);
            Assert.That(TrialProgression.TrySettle(result,wallet,out var paid), Is.True);
            Assert.That(paid.Gold, Is.EqualTo(10)); Assert.That(TrialProgression.BestSeconds, Is.EqualTo(35));
        }
        finally { Object.DestroyImmediate(root); PlayerPrefs.EndSandbox(); }
    }
}
#endif
