#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using UnityEditor;
using UnityEngine.TestTools;
using System.Collections;
using System.Linq;
using TMPro;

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
        actor.transform.position = room.EntryCenter; body.position = room.EntryCenter; Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Countdown), $"Entry center {room.EntryCenter}, actor {actor.transform.position}, timeScale {Time.timeScale}");
        actor.transform.position = new Vector2(-35, 0); body.position = new Vector2(-35, 0); Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Ready), "Leaving before start cancels countdown");
        actor.transform.position = room.EntryCenter; body.position = room.EntryCenter; Physics2D.SyncTransforms(); yield return null; yield return null;
        Debug.Log($"[Trial room QA] Entry: {room.EntryPhase}, actor {actor.transform.position}, timeScale {Time.timeScale}, panel {BunkerContext.Instance.Panels.IsAnyPanelOpen}");
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False);
        Assert.That(actor.activeInHierarchy, Is.False);
        Assert.That(PlayerRuntimeReference.CachedPlayer != actor, Is.True);
        var spawner = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(spawner.Station.IsInitialized, Is.True);
        Assert.That(Object.FindFirstObjectByType<UpgradeManager>(), Is.Not.Null);
        Assert.That(Object.FindFirstObjectByType<HUDManager>(), Is.Not.Null);
        Assert.That(RunStateManager.Instance.RouteGraph, Is.Null);
        RunStateManager.Instance.Trial.Advance(90);
        yield return CoreTestSupport.Await(() => room.EntryPhase == TrialEntryPhase.AwaitExit && actor.activeInHierarchy);
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), Is.EqualTo(scene));
        Assert.That(PlayerRuntimeReference.CachedPlayer, Is.SameAs(actor));
        Assert.That(RunStateManager.Instance.IsTrialRun, Is.False);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold + 30));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
        Assert.That(Object.FindFirstObjectByType<CharacterSpawner>(), Is.Null);
        Assert.That(Object.FindFirstObjectByType<UpgradeManager>(), Is.Null);
        actor.transform.position = new Vector2(-35, 0); body.position = new Vector2(-35, 0); Physics2D.SyncTransforms(); yield return null; yield return null;
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.Ready), "Exit resets room");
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

    [UnityTest] public IEnumerator TrialArenaUsesRealWavesWithoutSurfaceRouteAndReturnsAtCompletion()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseArena();
        yield return new ExitPlayMode();
    }

    private static IEnumerator ExerciseArena()
    {
        var run = RunStateManager.EnsureExists();
        var wallet = CurrencyManager.Instance;
        int gold = wallet.TotalGold, cores = wallet.TotalCores;
        var character = AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset");
        var stage = AssetDatabase.LoadAssetAtPath<StageProfileData>("Assets/_Project/Data/Stages/StageProfiles/StageProfile_01.asset");
        var rule = AssetDatabase.LoadAssetAtPath<WorldRuleData>("Assets/_Project/Data/World/Rules/WorldRule_None.asset");
        var stasis = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset");
        var room = Object.FindFirstObjectByType<BunkerTrialRoom>();
        Assert.That(room, Is.Not.Null);
        var floor = GameObject.Find("Trial - Floor")?.GetComponent<UnityEngine.Tilemaps.Tilemap>();
        Assert.That(floor != null && floor.HasTile(floor.WorldToCell(room.EntryCenter)), Is.True, "Use the existing bunker tile palette instead of the black archived football sprite.");
        Assert.That(GameObject.Find("FOOTBALL - Floor")?.GetComponent<SpriteRenderer>().enabled, Is.False);
        var bunkerActor = PlayerRuntimeReference.CachedPlayer;
        var baselineEnemies = EnemyHealth.ActiveInstances.ToArray();
        var sign = GameObject.Find("TrialEntrance").GetComponentInChildren<TMP_Text>();
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/Trial");
        foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
        {
            LocalizationService.Instance.SetLanguage(language); yield return null;
            sign.ForceMeshUpdate(); Assert.That(sign.isTextOverflowing, Is.False, "Trial station sign must fit");
        }
        RunSelectionManager.Instance.SelectCharacter(character);
        TeleportIntoTrial(bunkerActor, room);
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
        var modifiers = Object.FindFirstObjectByType<LevelModifiersApplier>();
        Assert.That(modifiers.IsInitialized, Is.True, "trial must bypass the surface route picker");
        var player = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
        var flow = RunFlowController.Instance;
        var anomaly = Object.FindFirstObjectByType<LevelAnomalyController>();
        Assert.That(run.RouteGraph, Is.Null);
        Assert.That(Object.FindFirstObjectByType<LevelChoiceManager>().IsChoosing, Is.False);
        var localZones = new System.Collections.Generic.List<LevelAnomalyController.LocalAnomalyZoneGeometry>();
        Assert.That(anomaly.ActiveAnomaly, Is.Null, "A bunker trial must use moving site-local zones, not the surface-wide anomaly.");
        anomaly.CollectActiveLocalZones(localZones);
        Assert.That(localZones.Count, Is.EqualTo(2));
        Assert.That(localZones.All(z => z.Type == LocalAnomalyType.Stasis), Is.True);
        var initialCenters = localZones.Select(z => z.Center).ToArray();
        var area = GameplayAreaService.Instance;
        var contours = Object.FindObjectsByType<LineRenderer>(FindObjectsSortMode.None).Where(line => line.name == "Trial Zone Boundary").ToArray();
        Assert.That(contours.Length, Is.EqualTo(2), "Physical local zones need exact readable boundaries.");
        foreach (var line in contours)
        {
            var box = line.GetComponentInParent<LocalAnomalyZone>().FocusArea as BoxCollider2D;
            Assert.That(box, Is.Not.Null);
            Assert.That(line.loop && !line.useWorldSpace && line.positionCount == 4, Is.True);
            for (int i = 0; i < line.positionCount; i++)
            {
                var corner = (Vector2)line.GetPosition(i) - box.offset;
                Assert.That(Mathf.Abs(corner.x), Is.EqualTo(box.size.x*.5f).Within(.001f));
                Assert.That(Mathf.Abs(corner.y), Is.EqualTo(box.size.y*.5f).Within(.001f));
            }
        }
        var hud = HUDManager.Instance;
        var objective = hud.GetComponentInChildren<RunRouteProgressView>(true);
        var label = CompactHudTestData.Get<TMP_Text>(objective, "objectiveText");
        var waveLabel = CompactHudTestData.Get<TMP_Text>(objective, "sectorText");
        var timer = CompactHudTestData.Get<TMP_Text>(hud, "timerText");
        var goldPreview = CompactHudTestData.Get<TMP_Text>(CompactHudTestData.Get<HudIconNumber>(hud, "goldCounter"), "valueText");
        foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
        {
            LocalizationService.Instance.SetLanguage(language); yield return null; yield return null;
            Assert.That(label.text, Is.EqualTo(LocalizationService.Instance.Get("trial.wave.stasis")));
            Assert.That(waveLabel.text, Is.EqualTo("1/3"));
            Assert.That(timer.gameObject.activeInHierarchy, Is.True);
            Assert.That(CompactHudTestData.Get<RunPressureMeter>(hud, "pressureMeter").gameObject.activeInHierarchy, Is.False);
            label.ForceMeshUpdate(); Assert.That(label.isTextOverflowing, Is.False);
            ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Trial/hud-" + language + ".png"); yield return null;
        }

        player.GetComponent<PlayerHealth>().AddMaxHealth(100000f); // fixture only, not a balance result
        Assert.That(ProductionAnomalySite.ActiveSites.Count, Is.Zero);
        yield return CoreTestSupport.Await(() => EnemyHealth.ActiveInstances.Any(enemy => !baselineEnemies.Contains(enemy)));
        var realEnemy = EnemyHealth.ActiveInstances.First(enemy => !baselineEnemies.Contains(enemy));
        var realLoot = realEnemy.SpawnLootPickup(realEnemy.transform.position);
        Assert.That(realLoot, Is.Not.Null, "Use the existing authored combat pickup.");
        var hazard = Object.FindFirstObjectByType<WorldHazardDirector>();
        var mines = Object.FindObjectsByType<EnemyBomberMovement>(FindObjectsSortMode.None)
            .Where(mine => mine.gameObject.name.Contains("TrialMine")).ToArray();
        Assert.That(mines.Length, Is.GreaterThanOrEqualTo(4), "Use actual mine-prefab obstacles distributed around the room.");
        var minePositions = mines.Select(mine => mine.transform.position).ToArray();
        yield return new WaitForSeconds(1f);
        anomaly.CollectActiveLocalZones(localZones);
        Assert.That(localZones.Count, Is.EqualTo(2));
        for (int i = 0; i < localZones.Count; i++)
        {
            Assert.That(Vector2.Distance(initialCenters[i],localZones[i].Center), Is.GreaterThan(.3f).And.LessThan(5f));
            Assert.That(area.IsInsidePlayableArea(localZones[i].Center, Mathf.Min(localZones[i].Size.x, localZones[i].Size.y)*.5f), Is.True);
        }
        for (int i = 0; i < mines.Length; i++)
        {
            if (mines[i] == null) continue;
            Assert.That(Vector3.Distance(minePositions[i],mines[i].transform.position), Is.LessThan(.05f), "Existing mines remain at their scattered positions.");
            Assert.That(area.IsInsidePlayableArea(mines[i].transform.position), Is.True);
        }
        Assert.That(hazard.AttacksStarted, Is.Zero, "Surface attacks must not run inside the bunker.");
        // Force one authored XP threshold only; the actual production level-up and reward screen run unchanged.
        var xp = ExperienceManager.Instance;
        var manager = UpgradeManager.Instance;
        xp.AddExperience(xp.ExpToNextLevel);
        yield return CoreTestSupport.Await(() => manager.IsChoosingUpgrade);
        yield return new WaitForSecondsRealtime(.8f);
        var buttons = Object.FindObjectsByType<RewardCardButton>(FindObjectsSortMode.None).Where(card => card.interactable).ToArray();
        Assert.That(buttons.Length, Is.GreaterThanOrEqualTo(2), "No replacement reward panel; original cards with frames are visible.");
        foreach (var card in buttons)
        {
            Assert.That(card.targetGraphic is UnityEngine.UI.Image img && img.sprite != null && img.enabled && img.gameObject.activeInHierarchy, Is.True);
            var frame = CompactHudTestData.Get<UnityEngine.UI.Image>(card.GetComponent<UpgradeCardView>(), "categoryFrameImage");
            Assert.That(frame != null && frame.sprite != null && frame.enabled && frame.gameObject.activeInHierarchy, Is.True,
                $"Authored reward outline is visible: {card.name}, {frame?.name}, active={frame != null && frame.gameObject.activeInHierarchy}");
        }
        foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
        {
            LocalizationService.Instance.SetLanguage(language); yield return null; yield return null;
            ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Trial/local-reward-" + language + ".png"); yield return null;
        }
        var hover = buttons[0].GetComponent<UICardHoverAnimation>();
        Assert.That(hover, Is.Not.Null);
        var visual = CompactHudTestData.Get<RectTransform>(hover, "target");
        float restingScale = visual.localScale.x;
        hover.OnPointerEnter(null);
        yield return new WaitForSecondsRealtime(.18f);
        Assert.That(visual.localScale.x, Is.GreaterThan(restingScale), "Existing authored hover makes the clickable card stand out.");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Trial/local-reward-hover.png"); yield return null;
        hover.OnPointerExit(null);
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        yield return CoreTestSupport.Await(() => manager.IsRewardQueueIdle);
        run.Trial.Advance(Mathf.Max(0, 30.1f - run.Trial.Elapsed));
        yield return null; yield return null;
        anomaly.CollectActiveLocalZones(localZones);
        Assert.That(localZones.Count, Is.EqualTo(2));
        Assert.That(localZones.All(z => z.Type == LocalAnomalyType.Gravity), Is.True);
        Assert.That(waveLabel.text, Is.EqualTo("2/3"));
        Assert.That(label.text, Is.EqualTo(LocalizationService.Instance.Get("trial.wave.gravity")));
        Assert.That(goldPreview.text, Is.EqualTo("10"));
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian); yield return null; yield return null;
        label.ForceMeshUpdate(); Assert.That(label.isTextOverflowing, Is.False);
        Assert.That(label.text, Is.EqualTo(LocalizationService.Instance.Get("trial.wave.gravity")));
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Trial/wave2-Russian.png"); yield return null;
        LocalizationService.Instance.SetLanguage(GameLanguage.English); yield return null;
        Assert.That(flow.IsExitUnlocked, Is.False); Assert.That(flow.HandleExitReached(), Is.False);
        run.Trial.Advance(Mathf.Max(0, 60.1f - run.Trial.Elapsed));
        yield return null; yield return null;
        anomaly.CollectActiveLocalZones(localZones);
        Assert.That(localZones.Count, Is.EqualTo(2));
        Assert.That(localZones.All(z => z.Type == LocalAnomalyType.Berserk), Is.True);
        Assert.That(waveLabel.text, Is.EqualTo("3/3"));
        Assert.That(label.text, Is.EqualTo(LocalizationService.Instance.Get("trial.wave.berserk")));
        Assert.That(goldPreview.text, Is.EqualTo("20"));
        Assert.That(run.GetCurrentGoldReward(RunEndReason.ReturnedToBunker), Is.Zero);
        run.Trial.Advance(99);
        yield return CoreTestSupport.Await(() => room.EntryPhase == TrialEntryPhase.AwaitExit && bunkerActor.activeInHierarchy);
        Assert.That(run.IsRunEnded, Is.True);
        Assert.That(wallet.TotalGold, Is.EqualTo(gold + 30));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
        Assert.That(TrialProgression.BestSeconds, Is.EqualTo(90));
        Assert.That(room.EntryPhase, Is.EqualTo(TrialEntryPhase.AwaitExit));
        Assert.That(bunkerActor.activeInHierarchy, Is.True);
        yield return null;
        Assert.That(EnemyHealth.ActiveInstances.Where(enemy => !baselineEnemies.Contains(enemy)), Is.Empty, "No trial enemies may remain in the bunker.");
        Assert.That(realLoot == null, Is.True, "Uncollected trial XP must also be removed.");
        Assert.That(sign.text, Does.Contain("90")); Assert.That(sign.text, Does.Contain("30"));
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Trial/local-result.png"); yield return null;
    }

    // Actual 90 game seconds with normal HP, standard speed, real movement,
    // station shots, damage, pickups and player-equivalent placement choices.
    [UnityTest, Timeout(240000)] public IEnumerator NaturalTrialBotSurvivalSettlesActualRecord()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseNaturalTrial();
        yield return new ExitPlayMode();
    }

    private static IEnumerator ExerciseNaturalTrial()
    {
        GameplayRandom.Begin(49);
        var wallet = CurrencyManager.Instance;
        int gold = wallet.TotalGold, cores = wallet.TotalCores;
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        var room = Object.FindFirstObjectByType<BunkerTrialRoom>();
        var bunkerActor = PlayerRuntimeReference.CachedPlayer;
        TeleportIntoTrial(bunkerActor, room);
        yield return CoreTestSupport.Await(() => room.IsCombatReady);
        var run = RunStateManager.Instance; var trial = run.Trial;
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var health = player.SpawnedPlayer.GetComponent<PlayerHealth>();
        var station = player.Station; var rig = station.Rig;
        Assert.That(health.MaxHealth, Is.EqualTo(100));
        int rewards = 0, kills = 0, nextWaveLogged = 0;
        float lastHp = health.CurrentHealth, nextThink = 0;
        using (var bot = new BotController(player.SpawnedPlayer.GetComponent<CharacterMovement2D>(), GameplayAreaService.Instance))
        {
            float deadline = Time.realtimeSinceStartup + 170f;
            while (Time.realtimeSinceStartup < deadline && !run.IsRunEnded && health != null && !health.IsDead && !trial.Result.HasValue)
            {
                lastHp = health.CurrentHealth; kills = run.GetCurrentRunKills();
                if (trial.Wave >= nextWaveLogged)
                {
                    Debug.Log($"[TrialNatural] wave={trial.Wave+1}, elapsed={trial.Elapsed:F1}, HP={lastHp:F1}, kills={kills}, parts={rig.Build.Items.Count}");
                    nextWaveLogged = trial.Wave + 1;
                }
                var manager = UpgradeManager.Instance;
                if (manager.IsChoosingUpgrade && manager.DebugCurrentChoices.Count > 0)
                {
                    bot.Pause("Choosing upgrade");
                    var cards = manager.DebugCurrentChoices.ToArray();
                    int selected = Enumerable.Range(0,cards.Length).OrderByDescending(i => Subject42GoldenPathTests.PartScore(rig.Build,cards[i])).First();
                    if (manager.DebugSelectCurrentChoice(selected))
                    {
                        rewards++; yield return null;
                        if (rig.Build.Reserve.Any(p => Subject42GoldenPathTests.FindPlacement(rig.Build,p.Kind).HasValue) && station.InputOwner.TryToggleConstructor())
                        {
                            foreach (var part in rig.Build.Reserve.ToArray())
                            {
                                var place = Subject42GoldenPathTests.FindPlacement(rig.Build,part.Kind);
                                if (place.HasValue) Assert.That(rig.Place(part.Kind,place.Value.cell,place.Value.turns), Is.True);
                            }
                            Assert.That(station.InputOwner.TryToggleConstructor(),Is.True);
                        }
                    }
                }
                if (Time.timeScale > 0f && manager.IsRewardQueueIdle)
                {
                    var target = EnemyHealth.ActiveInstances.Where(e => e != null && !e.IsDead).OrderBy(e => (e.transform.position - player.SpawnedPlayer.transform.position).sqrMagnitude).FirstOrDefault();
                    if (target != null) station.TestRigAimWorld = target.transform.position;
                    if (Time.time >= nextThink)
                    {
                        nextThink = Time.time + .12f;
                        bot.ObserveGoldenProjectiles();
                        bot.TickDirectedSurvival(trial.Elapsed);
                    }
                }
                else bot.Pause("Waiting for UI");
                yield return null;
            }
            if (station != null) station.TestRigAimWorld = null;
        }
        if (health != null && health.IsDead) lastHp = 0;
        yield return CoreTestSupport.Await(() => room.EntryPhase == TrialEntryPhase.AwaitExit && bunkerActor.activeInHierarchy);
        Assert.That(trial.Result.HasValue, Is.True);
        var result = trial.Result.Value;
        int expectedGold = (result.SurvivedSeconds / 30) * 10;
        Assert.That(result.Reason, Is.Not.EqualTo(TrialEndReason.Cancelled));
        Assert.That(wallet.TotalGold, Is.EqualTo(gold + expectedGold));
        Assert.That(wallet.TotalCores, Is.EqualTo(cores));
        Assert.That(TrialProgression.BestSeconds, Is.EqualTo(result.SurvivedSeconds));
        Debug.Log($"[TrialNatural] RESULT {result.Reason}, elapsed={result.SurvivedSeconds}, HP={lastHp:F1}, kills={kills}, upgrades={rewards}, gold={expectedGold}");
        GameplayRandom.End();
    }

    private static void TeleportIntoTrial(GameObject actor, BunkerTrialRoom room)
    {
        var body = actor.GetComponent<Rigidbody2D>();
        body.constraints = RigidbodyConstraints2D.FreezeAll;
        actor.transform.position = room.EntryCenter; body.position = room.EntryCenter; Physics2D.SyncTransforms();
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
