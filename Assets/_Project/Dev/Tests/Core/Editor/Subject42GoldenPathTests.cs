#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

[Category("Core")]
public sealed class Subject42GoldenPathTests
{
    private const string StartSceneKey = "Subject42GoldenPathTests.StartScene";

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        string previous = SessionState.GetString(StartSceneKey, "inactive");
        if (previous == "inactive") yield break;
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
        SessionState.EraseString(StartSceneKey);
        PlayerPrefs.EndSandbox();
        GameplayRandom.End();
    }

    [Test]
    public void BunkerBaselineRequiresAuthoredIdleComponentsAndDestroyedRunObjects()
    {
        var station = new GoldenBunkerComponentState("MainMenu|Station|SYSTEM/Player/Gera/Station", true, false);
        var rewardFlow = new GoldenBunkerComponentState("MainMenu|RewardFlow|SYSTEM/Player/Gera/Station", true, false);
        var baseline = new[] { station, rewardFlow };
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] { station, rewardFlow }, true), Is.True,
            "A newly loaded bunker may contain the same authored idle components as before the run.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, baseline, false), Is.False, "Tracked run objects survived.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] { station, rewardFlow, station }, true), Is.False, "Duplicate baseline path.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] { station }, true), Is.False, "Missing baseline component.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] {
            new GoldenBunkerComponentState(station.Key, true, true), rewardFlow }, true), Is.False, "Initialized/state/owner leak.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] {
            station, new GoldenBunkerComponentState(rewardFlow.Key, false, true) }, true), Is.False, "Even inactive pending reward is a leak.");
        Assert.That(GoldenPathResult.BunkerComponentsMatchBaseline(baseline, new[] {
            station, rewardFlow, new GoldenBunkerComponentState("UnexpectedStation", true, false) }, true), Is.False, "Unregistered active object.");
    }

    [TestCase(OrbitalRewardKind.ShootingDamage)]
    [TestCase(OrbitalRewardKind.ShootingRate)]
    [TestCase(OrbitalRewardKind.ContactDamage)]
    [TestCase(OrbitalRewardKind.ContactSize)]
    public void CategoryRewardRequiresExactlyOneIsolatedUpgrade(OrbitalRewardKind kind)
    {
        var before = OrbitalRunState.CreateDefault(42);
        // Exercise multiplication on an already upgraded state as well as the baseline.
        Assert.That(before.TryUpgradeCategory(kind), Is.True);
        OrbitalRunState Copy() => JsonUtility.FromJson<OrbitalRunState>(JsonUtility.ToJson(before));
        var after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        bool exact = GoldenPathResult.RewardDeltaIsExact(before, after, kind);
        Assert.That(exact, Is.True, () => CategoryFailureDetails(before, after, kind));

        after = Copy();
        after.Revision++;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Missing upgrade");
        after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        after.Revision = before.Revision + 1;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Double multiplier with one revision");
        after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        var other = kind == OrbitalRewardKind.ShootingDamage ? OrbitalRewardKind.ContactSize : OrbitalRewardKind.ShootingDamage;
        Assert.That(after.TryUpgradeCategory(other), Is.True);
        after.Revision = before.Revision + 1;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Unrelated category changed");
        after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        after.Rings[0].MountCapacity++;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Ring structure changed");
        after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        after.Modules[0].DamageLevel++;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Module changed");
        after = Copy();
        Assert.That(after.TryUpgradeCategory(kind), Is.True);
        after.Revision++;
        Assert.That(GoldenPathResult.RewardDeltaIsExact(before, after, kind), Is.False, "Revision must increase once");
    }

    private static string CategoryFailureDetails(OrbitalRunState before, OrbitalRunState after, OrbitalRewardKind kind)
    {
        string Multiplier(string name, float previous, float actual, float factor)
        {
            float expected = previous * factor;
            return $"{name}: before={previous.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"actual={actual.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"expected={expected.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} equal={actual == expected}";
        }
        return $"kind={kind}; Revision before={before.Revision} after={after.Revision} expected={before.Revision + 1}\n" +
            Multiplier("ShootingDamage", before.ShootingDamageMultiplier, after.ShootingDamageMultiplier, kind == OrbitalRewardKind.ShootingDamage ? 1.2f : 1f) + "\n" +
            Multiplier("ShootingRate", before.ShootingRateMultiplier, after.ShootingRateMultiplier, kind == OrbitalRewardKind.ShootingRate ? 1.15f : 1f) + "\n" +
            Multiplier("ContactDamage", before.ContactDamageMultiplier, after.ContactDamageMultiplier, kind == OrbitalRewardKind.ContactDamage ? 1.2f : 1f) + "\n" +
            Multiplier("ContactSize", before.ContactSizeMultiplier, after.ContactSizeMultiplier, kind == OrbitalRewardKind.ContactSize ? 1.15f : 1f) + "\n" +
            $"ringsEqual={before.Rings.Select(r => JsonUtility.ToJson(r)).SequenceEqual(after.Rings.Select(r => JsonUtility.ToJson(r)))}; " +
            $"modulesEqual={before.Modules.Select(m => JsonUtility.ToJson(m)).SequenceEqual(after.Modules.Select(m => JsonUtility.ToJson(m)))}\n" +
            $"before={JsonUtility.ToJson(before)}\nafter={JsonUtility.ToJson(after)}";
    }

    [UnityTest, Timeout(180000)]
    public IEnumerator ProductionVictoryBunkerAndSecondRun()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseOutcome(RunEndReason.Victory);
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator ProductionDeathBunkerAndSecondRun()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseOutcome(RunEndReason.PlayerDied);
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator ProductionReturnBunkerAndSecondRun()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseOutcome(RunEndReason.ReturnedToBunker);
    }

    private static void PrepareStartScreen()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(
            "Assets/_Project/Scenes/MainBuild/StartScreen.unity");
    }

    // Instantiate the scenario and its captured variables after EnterPlayMode reloads the domain.
    // GDD §§7, 12.4, 13.2. Shorten sector timers and deliver lethal damage directly.
    // The production route, exit trigger, reward, summary and wallet still own their transitions.
    private static IEnumerator ExerciseOutcome(RunEndReason reason)
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        GameplayRandom.Begin(49);
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        int gold = CurrencyManager.Instance.TotalGold;
        int cores = CurrencyManager.Instance.TotalCores;
        yield return Launch();
        var run = RunStateManager.Instance;
        int id = run.RunId;
        var config = run.CurrentConfig;
        string token = run.Expedition.Snapshot.RunToken;
        var build = run.OrbitalStationState.Telekinetic;
        var mask = build.PermanentField;
        Assert.That(mask, Is.EqualTo(PermanentGridProgression.DefaultMask));
        Assert.That(build.Items.Count, Is.EqualTo(1));
        var arc = AssetDatabase.LoadAssetAtPath<AnomalyItemData>("Assets/_Project/Data/Anomalies/AnomalyItems/Arc.asset");
        Assert.That(run.DebugTryGrantAnomalyItem(arc), Is.EqualTo(AnomalyGrantResult.Accepted));

        bool victory = reason == RunEndReason.Victory;
        int completed = victory ? RunRoute.FinalSector : 1;
        for (int sector = 1; sector <= completed; ++sector)
        {
            var node = run.CurrentSector.RouteNode;
            Assert.That(node.SectorNumber, Is.EqualTo(sector));
            var ownedBefore = build.Items.Concat(build.Reserve).Select(item => item.Id).ToArray();
            yield return CoreTestSupport.LeaveSectorViaExit();
            yield return CoreTestSupport.Await(() => UpgradeManager.Instance.IsRewardQueueIdle);
            Assert.That(build.PermanentField, Is.EqualTo(mask));
            Assert.That(build.Items.Concat(build.Reserve).Select(item => item.Id), Is.SupersetOf(ownedBefore));
            Assert.That(build.Items.Count + build.Reserve.Count, Is.EqualTo(ownedBefore.Length + 1));
            Assert.That(build.Items.Concat(build.Reserve).All(item => item.Level == 1), Is.True);
            Assert.That(Object.FindFirstObjectByType<CharacterSpawner>().Station.Rig.Editing, Is.False);
            Debug.Log($"[DirectedRoute] Sector {sector}: reward in reserve, field {PermanentGridProgression.UnlockedCount(mask)}/80");
            if (sector == RunRoute.FinalSector)
                yield return CoreTestSupport.Await(() => RunFlowController.Instance.Phase == RunPhase.FinalBossCombat);
            else
            {
                var map = Object.FindFirstObjectByType<LevelChoiceManager>();
                yield return CoreTestSupport.Await(() => map.IsChoosing);
                yield return EnterSector(node.Next.OrderBy(n => n.DurationSeconds).First());
            }
            Assert.That(run.CompletedLevels, Is.EqualTo(sector));
        }

        Assert.That(build.Reserve.Count, Is.EqualTo(completed));
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var station = player.Station;
        var power = player.SpawnedPlayer.GetComponents<MonoBehaviour>()
            .Single(component => component is IAnomalyPowerRuntime runtime && runtime.Type == arc.PowerType);
        Assert.That(power.isActiveAndEnabled, Is.True);
        int expectedGold = run.GetCurrentGoldReward(reason);
        Assert.That(expectedGold, Is.Positive);
        if (victory)
        {
            var boss = RunFlowController.Instance.FinalBoss;
            Assert.That(boss != null && boss.IsBoss && !boss.IsDead, Is.True);
            yield return Capture("boss");
            boss.TakeDamage(boss.CurrentHealth * 2f, boss.transform.position);
            Assert.That(RunFlowController.Instance.IsVictoryConfirmed, Is.True);
            expectedGold = run.GetCurrentGoldReward(reason);
        }
        else if (reason == RunEndReason.PlayerDied)
        {
            // Count installed items once, even when they span two cells. Keep both kinds of spare in reserve.
            Assert.That(run.GetRunSummarySnapshot(reason).OrbitalModuleCount, Is.Zero);
            Assert.That(build.Expand(), Is.False);
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            build.Grant(TelekineticPart.FR);
            build.Grant(TelekineticPart.DMG);
            Assert.That(station.Rig.Place(TelekineticPart.FR, Vector2Int.up), Is.True);
            Assert.That(station.Rig.Place(TelekineticPart.DMG, new Vector2Int(-1, -1)), Is.True);
            station.Interaction.CloseConstructor();
            build.Grant(TelekineticPart.Pistol);
            build.Grant(TelekineticPart.FR);
            var health = player.SpawnedPlayer.GetComponent<PlayerHealth>();
            bool lethalApplied = false;
            float deathDeadline = Time.realtimeSinceStartup + 4f;
            while (!lethalApplied && Time.realtimeSinceStartup < deathDeadline)
            {
                lethalApplied = health.TakeDamage(health.MaxHealth * 10f, Vector2.zero);
                if (!lethalApplied) yield return null;
            }
            Assert.That(lethalApplied, Is.True, "Existing invulnerability must expire before the lethal hit.");
            Assert.That(health.IsDead, Is.True);
            Assert.That(RunFlowController.Instance.Phase, Is.EqualTo(RunPhase.Stopped));
            Assert.That(Time.timeScale, Is.Zero);
            var death = Object.FindFirstObjectByType<DeathResultPresentation>();
            Assert.That(Field<TMP_Text>(death, "gold").text, Is.EqualTo(expectedGold.ToString()));
            var localization = LocalizationService.Instance;
            var originalLanguage = localization.CurrentLanguage;
            foreach (var language in new[] { GameLanguage.English, GameLanguage.Russian })
            {
                localization.SetLanguage(language);
                var labels = Field<RectTransform>(death, "window").GetComponentsInChildren<TMP_Text>()
                    .Select(label => label.text).ToArray();
                foreach (string key in new[] { "result.rig", "result.weapons", "result.modules", "result.gridCells" })
                {
                    Assert.That(localization.HasKey(key), Is.True, key);
                    Assert.That(labels, Does.Contain(localization.Get(key)), key);
                }
                Assert.That(Field<TMP_Text>(death, "rings").text, Is.EqualTo("1"));
                Assert.That(Field<TMP_Text>(death, "modules").text, Is.EqualTo("2"));
                Assert.That(Field<TMP_Text>(death, "core").text, Is.EqualTo("8/80"), "Permanent field summary must show usable cells, not 9x9 envelope.");
                yield return Capture(language == GameLanguage.English ? "death" : "death-Russian");
            }
            localization.SetLanguage(originalLanguage);
            Click(Field<Button>(death, "bunkerButton"));
        }
        else
        {
            var pause = Object.FindFirstObjectByType<PauseMenuUI>();
            pause.Pause();
            Assert.That(pause.IsPaused, Is.True);
            pause.MainMenu();
            var overview = Object.FindFirstObjectByType<PauseBuildOverview>();
            Assert.That(overview.IsConfirming, Is.True);
            Assert.That(run.IsActiveRun(id), Is.True);
            yield return Capture("return");
            Click(Field<Button>(overview, "confirmButton"));
        }

        yield return AwaitBunker();
        Assert.That(run.IsRunEnded, Is.True);
        Assert.That(station == null && power == null, Is.True, "Previous combat objects survived unloading MVP.");
        Assert.That(run.CurrentSector, Is.Null);
        Assert.That(run.Expedition, Is.Null);
        Assert.That(run.OrbitalStationState, Is.Null);
        Assert.That(run.AnomalyInventory.IsEmpty, Is.True);

        var presenter = Object.FindFirstObjectByType<BunkerRunSummaryPresenter>();
        yield return CoreTestSupport.Await(() => Field<RunSummary>(presenter, "displayedSummary") != null);
        var summary = Field<RunSummary>(presenter, "displayedSummary");
        Assert.That(summary.EndReason, Is.EqualTo(reason));
        Assert.That(summary.CompletedLevels, Is.EqualTo(completed));
        Assert.That(summary.SectorNumber, Is.EqualTo(victory ? RunRoute.FinalSector : 2));
        Assert.That(summary.GridSize, Is.EqualTo(9));
        Assert.That(summary.GridUnlockedCells, Is.EqualTo(8));
        Assert.That(summary.InstalledWeapons, Is.EqualTo(1));
        Assert.That(summary.OrbitalModuleCount, Is.EqualTo(reason == RunEndReason.PlayerDied ? 2 : 0));
        Assert.That(summary.GoldEarned, Is.EqualTo(expectedGold));
        Assert.That(summary.Cores.RunToken, Is.EqualTo(token));
        Assert.That(summary.Cores.SectorCores, Is.EqualTo(victory ? config.VictoryCores : 0));
        Assert.That(summary.Cores.FirstClearCores, Is.EqualTo(victory ? config.FirstClearCores : 0));
        string displayedGold = string.Format(LocalizationService.Instance.Get("bunker.summary_gold"), expectedGold);
        var notification = Field<CanvasGroup>(presenter, "notificationGroup");
        Assert.That(notification.alpha, Is.Positive);
        Assert.That(notification.GetComponentsInChildren<TMP_Text>().Select(text => text.text), Does.Contain(displayedGold));
        gold += expectedGold;
        cores += summary.Cores.Total;
        AssertWallet(gold, cores);
        Assert.That(run.TryConsumeLastRunSummary(out _), Is.False);
        Assert.That(run.EndRun(reason, id), Is.Null);
        AssertWallet(gold, cores);
        yield return Capture("bunker-" + reason);

        yield return Launch();
        Assert.That(run.RunId, Is.Not.EqualTo(id));
        Assert.That(run.EndRun(reason, id), Is.Null, "A stale callback ended the next run.");
        Assert.That(run.IsActiveRun(run.RunId), Is.True);
        Assert.That(run.CompletedLevels, Is.Zero);
        Assert.That(run.PickedUpgrades, Is.Empty);
        Assert.That(run.AnomalyInventory.IsEmpty, Is.True);
        Assert.That(run.Expedition.Snapshot.RunToken, Is.Not.EqualTo(token));
        Assert.That(run.Expedition.Snapshot.Total, Is.Zero);
        Assert.That(UpgradeManager.Instance.IsRewardQueueIdle, Is.True);
        var fresh = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(fresh.SpawnedPlayer.GetComponents<IAnomalyPowerRuntime>(), Is.Empty);
        var hp = fresh.SpawnedPlayer.GetComponent<PlayerHealth>();
        Assert.That(hp.CurrentHealth, Is.EqualTo(hp.MaxHealth));
        var rig = fresh.Station.Rig;
        Assert.That(rig.Build, Is.Not.SameAs(build));
        Assert.That(rig.Build.PermanentField, Is.EqualTo(mask));
        Assert.That(PermanentGridProgression.UnlockedCount(rig.Build.PermanentField), Is.EqualTo(8));
        Assert.That(rig.Build.Reserve, Is.Empty);
        var gun = rig.Build.Items.Single();
        Assert.That(gun.Kind, Is.EqualTo(TelekineticPart.Pistol));
        Assert.That(gun.Level, Is.EqualTo(1));
        Assert.That(rig.ActiveLinkMarks, Is.Zero);
        Assert.That(rig.ActiveSlows, Is.Zero);
        Assert.That(rig.EchoShots, Is.Zero);
        Assert.That(Time.timeScale, Is.Positive);
        AssertWallet(gold, cores);
        yield return Capture("next-" + reason);
    }

    private static IEnumerator AwaitBunker() => CoreTestSupport.Await(() =>
        SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
        !SceneTransitionOverlay.IsTransitioning && Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true });

    private static IEnumerator Launch()
    {
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>(
            "Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
        yield return null;
        var graph = Field<RunRouteGraph>(starter, "surfaceGraph");
        yield return EnterSector(graph.Entries.OrderBy(node => node.DurationSeconds).First());
    }

    private static IEnumerator EnterSector(RouteNode node)
    {
        Click(GameObject.Find($"Route location {node.SectorNumber}-{node.Row + 1}").GetComponent<Button>());
        yield return null;
        Click(GameObject.Find("Route confirm").GetComponent<Button>());
        yield return null;
        if (node.SectorNumber == 1)
            Click(Object.FindFirstObjectByType<ExpeditionTaskPicker>().transform.Find("TaskPanel/Launch").GetComponent<Button>());
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP" &&
            ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning &&
            RunStateManager.Instance.CurrentLevel == node.SectorNumber && RunFlowController.Instance.Phase == RunPhase.NormalSector);
        var run = RunStateManager.Instance;
        Assert.That(run.IsDevelopmentRun, Is.False);
        Assert.That(TutorialController.IsActive, Is.False);
        Assert.That(run.CurrentSector.RouteNode, Is.SameAs(node));
    }

    private static void Click(Button button)
    {
        Assert.That(button.isActiveAndEnabled && button.IsInteractable(), Is.True, button.name);
        button.onClick.Invoke();
    }

    private static T Field<T>(Object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instance);

    private static void AssertWallet(int gold, int cores)
    {
        Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(gold));
        Assert.That(PlayerPrefs.GetInt("TOTAL_GOLD"), Is.EqualTo(gold));
        Assert.That(CurrencyManager.Instance.TotalCores, Is.EqualTo(cores));
        Assert.That(PlayerPrefs.GetInt(CurrencyManager.CoresKey), Is.EqualTo(cores));
    }

    private static IEnumerator Capture(string label)
    {
        const string output = "Artifacts/GeneratedQA/Demo8";
        System.IO.Directory.CreateDirectory(output);
        yield return null;
        ScreenCapture.CaptureScreenshot($"{output}/{label}.png");
        yield return null;
    }
}
#endif
