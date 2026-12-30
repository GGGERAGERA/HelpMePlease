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
        BunkerDebugTools.SetGameView1600();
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

    // Unlike the accelerated transition smoke: no timer assignment, teleport, invulnerability or direct enemy damage.
    [UnityTest, Timeout(150000)]
    public IEnumerator FirstVisitGuidance()
    {
        PrepareStartScreen();
        BunkerDebugTools.SetGameView1600();
        yield return new EnterPlayMode();
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        yield return new WaitForSecondsRealtime(4f);
        var hud = Object.FindFirstObjectByType<BunkerHudView>();
        var label = Field<TMPro.TMP_Text>(hud, "objectiveTitle");
        yield return Capture("guide-door");
        var range = Object.FindFirstObjectByType<BunkerTrialRoom>();
        Assert.That(Field<TMPro.TMP_Text>(range, "roomLabel").isActiveAndEnabled, Is.False,
            "The locked room sign must not show through the fog.");
        Assert.That(label.text, Does.Contain("ВЫЛАЗКА"));
        Assert.That(CurrencyManager.Instance.TryGrantCoresOnce("test/guide", 4, () => { }), Is.True);
        yield return null;
        yield return null;
        yield return Capture("guide-terminal");
        Assert.That(label.text, Does.Contain("ТЕРМИНАЛ"));
        Assert.That(Field<TMPro.TMP_Text>(hud, "objectiveText").text, Does.Contain("вложено 0/5"));
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator CarrierSequenceFromBunker()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseCarrierSequence();
    }

    private static IEnumerator ExerciseCarrierSequence()
    {
        GameplayRandom.Begin(49);
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        yield return Launch();
        var run = RunStateManager.Instance;
        for (int sector = 1; sector <= 5; sector++)
        {
            var node = run.CurrentSector.RouteNode;
            var world = LevelAnomalyController.Instance;
            var player = Object.FindFirstObjectByType<CharacterSpawner>();
            player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            Assert.That(node.SectorNumber, Is.EqualTo(sector));
            Assert.That(Object.FindObjectsByType<AnomalyCarrier>(FindObjectsSortMode.None), Is.Empty);
            if (sector == 5) break;

            if (sector > 1)
            {
                // Normal enemy refill, without the starting pistol killing our subject off-screen.
                player.Station.enabled = false;
                yield return CoreTestSupport.Await(() => world.Carrier != null);
                var carrier = world.Carrier;
                var kind = sector == 2 ? AnomalyCarrier.Field.Stasis :
                    sector == 3 ? AnomalyCarrier.Field.Berserk : AnomalyCarrier.Field.Jammer;
                Assert.That(carrier.Kind, Is.EqualTo(kind));
                yield return CoreTestSupport.Await(() => carrier.Active);
                Assert.That(Object.FindObjectsByType<AnomalyCarrier>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
                Debug.Log($"[Carrier42] sector {sector} {kind} {carrier.name} @ {RunFlowController.Instance.SectorElapsedTime:F1}s");
                player.Station.enabled = true;
            }
            yield return CoreTestSupport.LeaveSectorViaExit();
            yield return CoreTestSupport.Await(() => UpgradeManager.Instance.IsRewardQueueIdle);
            var map = Object.FindFirstObjectByType<LevelChoiceManager>();
            yield return CoreTestSupport.Await(() => map.IsChoosing);
            yield return EnterSector(node.Next.OrderBy(n => n.DurationSeconds).First());
        }
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator ResourceNodeContactAndClickPayOnce()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseResourceNodes();
    }

    private static IEnumerator ExerciseResourceNodes()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        yield return Launch();
        var hero = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.transform;
        var station = Object.FindFirstObjectByType<CharacterSpawner>().Station;
        var wallet = CurrencyManager.Instance;
        var config = Object.FindFirstObjectByType<ProductionExplorationSectorController>().Config;
        yield return CoreTestSupport.Await(() => station.InputOwner.CanUseDebugPlacement);
        Assert.That(config.ClickPropPrefabs.Length, Is.GreaterThanOrEqualTo(2));
        foreach (var prefab in config.ClickPropPrefabs)
        {
            int before = wallet.TotalGold;
            var node = Object.Instantiate(prefab, hero.position + Vector3.right * 1.65f, Quaternion.identity);
            node.Initialize(hero, config);
            var area = node.GetComponent<BoxCollider2D>();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(wallet.TotalGold, Is.EqualTo(before), "Click range alone must not auto-collect.");
            float scale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                node.transform.position = hero.position;
                Physics2D.SyncTransforms();
                Assert.That(node.TryCollectAt(area.bounds.center), Is.False);
                yield return null;
                Assert.That(wallet.TotalGold, Is.EqualTo(before));
            }
            finally { Time.timeScale = scale; }

            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(area.enabled, Is.False, $"{prefab.name} feet={hero.position}, area={area.bounds}, can={station.InputOwner.CanTransition}");
            int afterContact = wallet.TotalGold;
            Assert.That(afterContact - before, Is.InRange(5, 15));
            Assert.That(node.TryCollectAt(hero.position), Is.False);
            yield return new WaitForFixedUpdate();
            Assert.That(wallet.TotalGold, Is.EqualTo(afterContact));

            var next = Object.Instantiate(prefab, hero.position, Quaternion.identity);
            next.Initialize(hero, config);
            Physics2D.SyncTransforms();
            var point = next.GetComponent<BoxCollider2D>().bounds.center;
            Assert.That(next.TryCollectAt(point), Is.True);
            Assert.That(next.TryCollectAt(point), Is.False);
            int afterClick = wallet.TotalGold;
            Assert.That(afterClick - afterContact, Is.InRange(5, 15));
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(wallet.TotalGold, Is.EqualTo(afterClick));
            var mover = hero.GetComponent<CharacterMovement2D>();
            var prior = mover.DirectionalInputFilter;
            var walking = Object.Instantiate(prefab, hero.position + Vector3.right * 1.65f, Quaternion.identity);
            walking.Initialize(hero, config);
            var walkingArea = walking.GetComponent<BoxCollider2D>();
            var start = hero.position;
            try
            {
                mover.DirectionalInputFilter = _ => Vector2.right;
                yield return CoreTestSupport.Await(() => !walkingArea.enabled);
            }
            finally { mover.DirectionalInputFilter = prior; }
            Assert.That(hero.position.x, Is.GreaterThan(start.x));
            Assert.That(wallet.TotalGold - afterClick, Is.InRange(5, 15));
            Debug.Log($"[Node42] walk={wallet.TotalGold-afterClick} distance={hero.position.x-start.x:0.00}m");
            Debug.Log($"[Node42] {prefab.name} body={afterContact-before}, pointer={afterClick-afterContact}");
        }
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator EasyOpeningFromBunker()
    {
        BunkerDebugTools.SetGameView1600();
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseEasyOpening();
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator LevelBurstKeepsControlAndDrainsAtExit()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseBurst();
    }

    private static IEnumerator ExerciseBurst()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        yield return Launch();
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        var manager = UpgradeManager.Instance;
        var station = Object.FindFirstObjectByType<CharacterSpawner>().Station;
        var build = station.Rig.Build;
        int received = 0;
        manager.RewardCommitted += _ => received++;
        manager.ShowLevelUpChoices(2);
        manager.ShowLevelUpChoices(3);
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        float start = Time.time;
        yield return null;
        Assert.That(manager.IsRewardQueueIdle, Is.True);
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        yield return CoreTestSupport.Await(() => manager.IsChoosingUpgrade);
        Assert.That(Time.time - start, Is.InRange(4.95f, 5.5f));
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        manager.ShowLevelUpChoices(4);
        Assert.That(manager.IsChoosingUpgrade, Is.False);
        yield return CoreTestSupport.LeaveSectorViaExit(false);
        Assert.That(manager.DebugCurrentRewardRequest, Is.Not.Null, "Banked level precedes sector reward.");
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        yield return CoreTestSupport.Await(() => manager.IsChoosingUpgrade);
        Assert.That(manager.DebugCurrentRewardRequest, Is.Null, "Category reward must follow.");
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<LevelChoiceManager>().IsChoosing);
        Assert.That(received, Is.EqualTo(4));
        Assert.That(build.Reserve.Count, Is.EqualTo(4));
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator MergeCuesOnlyOnAcceptedQualityChange()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseMergeAudio();
    }

    private static IEnumerator ExerciseMergeAudio()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        yield return Launch();
        var station = Object.FindFirstObjectByType<CharacterSpawner>().Station;
        var rig = station.Rig;
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        var keep = rig.Build.Items.Single();
        var audio = AudioService.Instance;
        var played = new System.Collections.Generic.List<AudioCueId>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var offer = typeof(TelekineticRig).GetMethod("TryOfferWeaponMerge", flags);
        var accept = typeof(TelekineticRig).GetMethod("ResolveWeaponMerge", flags);
        audio.DebugCuePlayed += played.Add;
        try
        {
            foreach (int grade in new[] { 1, 2 })
            {
                var donor = rig.Build.Grant(keep.Kind);
                donor.Level = grade;
                played.Clear();
                Assert.That(offer.Invoke(rig, new object[] { keep, donor }), Is.True);
                Assert.That(accept.Invoke(rig, new object[] { false }), Is.False);
                Assert.That(played, Is.Empty);
                Assert.That(offer.Invoke(rig, new object[] { keep, donor }), Is.True);
                Assert.That(accept.Invoke(rig, new object[] { true }), Is.True);
                Assert.That(keep.Level, Is.EqualTo(grade + 1));
                Assert.That(played, Is.EqualTo(new[] { grade == 1 ? AudioCueId.ModuleInstall : AudioCueId.MergeComplete }));
                if (grade == 2)
                {
                    var voices = audio.GetComponentsInChildren<AudioSource>();
                    Assert.That(voices.Any(s => s.isPlaying && s.clip != null && s.clip.name == "CoreInvestComplete"
                        && s.volume > 0f && s.pitch > 1f && s.priority <= 68), Is.True,
                        "The final merge must play at least at the priority of a normal install (128 - 60).");
                }
            }
        }
        finally { audio.DebugCuePlayed -= played.Add; }
        yield return new WaitForSecondsRealtime(.35f);
        int before = rig.ShotsFired;
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        yield return CoreTestSupport.Await(() => rig.ShotsFired > before);
        var shots = audio.GetComponentsInChildren<AudioSource>()
            .Where(s => s.clip != null && !s.loop && s.isPlaying && s.volume > 0f && s.pitch < .9f).ToArray();
        Assert.That(shots, Is.Not.Empty, "A rank III pistol must start a pitched shot source.");
        Debug.Log($"[DemoSound] {shots[0].clip.name} pitch={shots[0].pitch}");
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator ArmoryThreeOffersEquipsAndFiresSniper()
    {
        PrepareStartScreen();
        // Fund only the station purchases. The weapon must come from a live reward.
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        PlayerPrefs.SetInt("TOTAL_GOLD", 1700);
        yield return new EnterPlayMode();
        yield return ExerciseSniper();
    }

    private static IEnumerator ExerciseSniper()
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        GameplayRandom.Begin(49);
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        var upgrades = BunkerStationProgressionService.Instance;
        const BunkerStationId armory = BunkerStationId.Weapon;
        int initialGold = CurrencyManager.Instance.TotalGold;
        for (int level = 2; level <= 3; level++)
        {
            Assert.That(upgrades.TryUpgrade(armory), Is.True, "Armory " + level);
            Assert.That(BunkerStationProgressionService.GetStoredLevel(armory), Is.EqualTo(level));
        }
        Assert.That(CurrencyManager.Instance.TotalGold, Is.LessThan(initialGold));
        yield return Launch();
        var station = Object.FindFirstObjectByType<CharacterSpawner>().Station;
        var build = station.Rig.Build;
        Assert.That(build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
        Assert.That(build.Reserve, Is.Empty);
        var rewards = UpgradeManager.Instance;
        yield return CoreTestSupport.Await(() => rewards.IsChoosingUpgrade);
        var offered = rewards.DebugCurrentChoices.Cast<OrbitalRewardData>()
            .Select(c => OrbitalRewardProvider.GetRigPart(c.RewardKind)).ToList();
        int index = offered.IndexOf(TelekineticPart.Sniper);
        Debug.Log($"[DemoSniper] armory=3 opening={string.Join(",", offered)} index={index}");
        Assert.That(index, Is.GreaterThanOrEqualTo(0), "Expected sniper in the seeded opening draw.");
        yield return new WaitForSecondsRealtime(.55f);
        yield return Capture("armory-three-offer");
        Assert.That(rewards.DebugSelectCurrentChoice(index), Is.True);
        yield return CoreTestSupport.Await(() => rewards.IsRewardQueueIdle);
        var sniper = build.Reserve.Single();
        Assert.That(sniper.Kind, Is.EqualTo(TelekineticPart.Sniper));
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        var position = FindPlacement(build, sniper.Kind);
        Assert.That(position.HasValue, Is.True, "Sniper must fit alongside the starting pistol.");
        Assert.That(station.Rig.Place(sniper.Kind, position.Value.cell, position.Value.turns), Is.True);
        Assert.That(build.Reserve, Is.Empty);
        Assert.That(build.Items, Does.Contain(sniper));
        Assert.That(sniper.Shots, Is.Zero);
        yield return new WaitForSecondsRealtime(.35f);
        yield return Capture("armory-three-installed");
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        yield return CoreTestSupport.Await(() => sniper.Shots > 0);
        Debug.Log($"[DemoSniper] equipped={sniper.Kind} rank={sniper.Level} shots={sniper.Shots} cell={sniper.Position}");
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator OpeningModuleWaitsAfterLevelAtTwentyOneSeconds()
    {
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ExerciseLateOpening();
    }

    private static IEnumerator ExerciseLateOpening()
    {
        GameplayRandom.Begin(49);
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        yield return Launch();
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        var flow = RunFlowController.Instance;
        var rewards = UpgradeManager.Instance;
        yield return CoreTestSupport.Await(() => rewards.IsChoosingUpgrade);
        Assert.That(rewards.DebugSelectCurrentChoice(0), Is.True);
        yield return CoreTestSupport.Await(() => flow.SectorElapsedTime >= 21f);
        rewards.ShowLevelUpChoices(2);
        int weapon = rewards.DebugCurrentChoices.ToList().FindIndex(c => c is OrbitalRewardData part &&
            OrbitalRewardProvider.GetRigPart(part.RewardKind) is TelekineticPart kind && TelekineticRig.WeaponKind(kind));
        Assert.That(weapon, Is.GreaterThanOrEqualTo(0));
        Assert.That(rewards.DebugSelectCurrentChoice(weapon), Is.True);
        float start = flow.SectorElapsedTime;
        yield return null;
        yield return CoreTestSupport.Await(() => rewards.IsChoosingUpgrade);
        float gap = flow.SectorElapsedTime - start;
        Debug.Log($"[Opening42] late level at {start:F2}, next offer at {flow.SectorElapsedTime:F2}, gap {gap:F2}");
        Assert.That(gap, Is.InRange(4.95f, 5.5f));
        Assert.That(flow.IsExitUnlocked, Is.False);
        Assert.That(rewards.DebugCurrentChoices, Is.Not.Empty);
        Assert.That(rewards.DebugCurrentChoices.All(c => c is OrbitalRewardData part &&
            OrbitalRewardProvider.GetRigPart(part.RewardKind) is TelekineticPart kind && !TelekineticRig.WeaponKind(kind)), Is.True);
        Assert.That(rewards.DebugSelectCurrentChoice(0), Is.True);
    }

    private static IEnumerator ExerciseEasyOpening()
    {
        if (Subject42CombatProbe.Requested) Subject42CombatProbe.Attach();
        GameplayRandom.Begin(49);
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return AwaitBunker();
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        yield return Launch();
        var run = RunStateManager.Instance;
        Assert.That(run.CurrentSector.RouteNode.Difficulty, Is.EqualTo(RouteDifficulty.Easy));
        // Isolate the fallback when the player has earned no XP or drops.
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        var station = Object.FindFirstObjectByType<CharacterSpawner>().Station;
        var build = station.Rig.Build;
        var flow = RunFlowController.Instance;
        var rewards = UpgradeManager.Instance;
        foreach (var weapon in new[] { true, false })
        {
            yield return CoreTestSupport.Await(() => rewards.IsChoosingUpgrade);
            float at = flow.SectorElapsedTime;
            Debug.Log($"[Opening42] weapon={weapon} time={at:F2} parts={build.Items.Count}");
            Assert.That(at, Is.InRange(weapon ? 10f : 22f, weapon ? 11f : 23f));
            var cards = rewards.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
            Assert.That(cards, Is.Not.Empty);
            Assert.That(cards.All(c => OrbitalRewardProvider.GetRigPart(c.RewardKind) is TelekineticPart kind && TelekineticRig.WeaponKind(kind) == weapon), Is.True);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Capture(weapon ? "opening-weapon" : "opening-module");
            Assert.That(rewards.DebugSelectCurrentChoice(0), Is.True);
            Assert.That(rewards.DebugSelectCurrentChoice(0), Is.False);
            yield return CoreTestSupport.Await(() => rewards.IsRewardQueueIdle);
            Assert.That(build.Reserve.Count, Is.EqualTo(1));
            var part = build.Reserve.Single();
            Assert.That(part.IsWeapon, Is.EqualTo(weapon));
            Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
            var position = FindPlacement(build, part.Kind);
            Assert.That(position.HasValue, Is.True);
            Assert.That(station.Rig.Place(part.Kind, position.Value.cell, position.Value.turns), Is.True);
            if (!weapon) Assert.That(station.Rig.LinkedWeapons(part), Is.Positive);
            yield return Capture(weapon ? "opening-board" : "opening-linked");
            yield return new WaitForSecondsRealtime(.35f);
            Assert.That(flow.SectorElapsedTime, Is.EqualTo(at).Within(.25f));
            Assert.That(rewards.IsChoosingUpgrade, Is.False);
            Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        }
        Assert.That(flow.IsExitUnlocked, Is.False);
        Assert.That(build.Items.Count, Is.EqualTo(3));
        yield return CoreTestSupport.LeaveSectorViaExit();
        Assert.That(build.Reserve.Count, Is.EqualTo(1));
    }

    [UnityTest, Timeout(600000)]
    public IEnumerator DirectedCombatVictoryWithPhysicalExits()
    {
        PrepareStartScreen();
        PlayerPrefs.SetInt("TOTAL_GOLD", 100);
        yield return new EnterPlayMode();
        yield return PlayDirectedRoute();
    }

    // Opt in with -demoAudit. Each pair uses a fresh production profile, identical seed,
    // movement and draft policy. Decisions and subsequent drops can diverge after combat.
    private static readonly int[] AuditCases = Enumerable.Range(0, 16).ToArray();

    [UnityTest, Timeout(480000)]
    public IEnumerator DemoAudit([ValueSource(nameof(AuditCases))] int sample)
    {
        if (!System.Environment.GetCommandLineArgs().Contains("-demoAudit"))
            Assert.Ignore("Manual demo run comparison");
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return PlayDirectedRoute(new Audit(sample));
    }

    [Test]
    public void DemoPerfWindowIsBoundedAndResetsBetweenPhases()
    {
        var window = new Subject42CombatProbe.Window();
        window.Add(0f, 900);
        window.Add(float.NaN, 900);
        window.Add(float.PositiveInfinity, 900);
        for (int i = 0; i < 19; i++) window.Add(.0155f, 4);
        window.Add(.0525f, 36);
        Assert.That(window.Count, Is.EqualTo(20));
        Assert.That(window.Seconds, Is.EqualTo(.347).Within(.00001));
        Assert.That(window.P95(), Is.EqualTo(16));
        Assert.That(window.Over33, Is.EqualTo(1));
        Assert.That(window.PeakEnemies, Is.EqualTo(36));
        Assert.That(window.WorstMs, Is.EqualTo(52.5f).Within(.01f));
        window.Clear();
        Assert.That(window.Count, Is.Zero);
        Assert.That(window.Seconds, Is.Zero);
        Assert.That(window.Over33, Is.Zero);
        Assert.That(window.PeakEnemies, Is.Zero);
        Assert.That(window.WorstMs, Is.Zero);
        window.Add(1.5f, 1);
        Assert.That(window.P95(), Is.EqualTo(1001));
    }

    [Test]
    public void DemoPerfSeparatesUnityAndWallClockPeaksWithoutBridgingGaps()
    {
        var peaks = new Subject42CombatProbe.Peaks();
        void Add(int frame, double unity, double wall) =>
            peaks.Add(new Subject42CombatProbe.Interval { Frame = frame, UnityMs = unity, WallMs = wall });
        // Values from the earlier Windows capture. The last row is a synthetic neighbour.
        Add(50935, 119.4, 25.0);
        Add(51219, 132.8, 205.3);
        Add(51220, 237.8, 144.0);
        Add(51221, 12, 12);
        Assert.That(peaks.WallOver33, Is.EqualTo(2));
        Assert.That(peaks.UnityPeak.Sample.Frame, Is.EqualTo(51220));
        Assert.That(peaks.WallPeak.Sample.Frame, Is.EqualTo(51219));
        Assert.That(peaks.UnityPeak.Sample.WallMs, Is.EqualTo(144));
        Assert.That(peaks.WallPeak.Sample.UnityMs, Is.EqualTo(132.8));
        Assert.That(peaks.WallPeak.Before.Frame, Is.Zero, "A gap must not join unrelated frames.");
        Assert.That(peaks.WallPeak.After.Frame, Is.EqualTo(51220));
        Assert.That(peaks.UnityPeak.Before.Frame, Is.EqualTo(51219));
        Assert.That(peaks.UnityPeak.After.Frame, Is.EqualTo(51221));
        peaks.Clear();
        Assert.That(peaks.UnityPeak.Sample.Frame, Is.Zero);
        Assert.That(peaks.WallPeak.Sample.Frame, Is.Zero);
        Assert.That(peaks.WallOver33, Is.Zero);
    }

    // Explicit invocation through TutorialVerificationRunner, without changing Editor launch flags.
    [UnityTest, Explicit("Single natural run with real-time late combat"), Timeout(1200000)]
    public IEnumerator ProfileLateCombatFromBunker()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                Assert.Ignore("An open scene has unsaved edits.");
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return ProfileSingleRun();
    }

    private static IEnumerator ProfileSingleRun()
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        var probe = Subject42CombatProbe.Attach();
        // Keep the existing Pistol preference, clean inventory and normal death conditions.
        // Leave the early sectors accelerated. The probe ignores those frame intervals.
        yield return PlayDirectedRoute(new Audit(16) { Profile = true });
        yield return null;
        yield return null;
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(RunEndService.BunkerSceneName));
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        Assert.That(Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None), Is.Empty);
        Debug.Log($"[DemoCoverage] s4={probe.SectorFourFrames} s5={probe.SectorFiveFrames} boss1={probe.FirstPhaseFrames} boss2={probe.SecondPhaseFrames}");
        if (probe.SectorFourFrames < 30 || probe.SectorFiveFrames < 30 ||
            probe.FirstPhaseFrames < 30 || probe.SecondPhaseFrames < 30)
            Assert.Inconclusive("Not enough normal-speed frames in every segment. Keep partial results separate.");
    }

    // Consecutive runs on one disposable profile. Time counts only controllable combat.
    [UnityTest, Timeout(2700000)]
    public IEnumerator DemoEndurance()
    {
        if (!System.Environment.GetCommandLineArgs().Contains("-demoSoak"))
            Assert.Ignore("Manual 30 minute demo soak");
        PrepareStartScreen();
        yield return new EnterPlayMode();
        yield return Endurance();
    }

    private static IEnumerator Endurance()
    {
        Assert.That(PlayerPrefs.IsFreshSandbox, Is.True);
        bool profile = Subject42CombatProbe.Requested;
        if (profile) Subject42CombatProbe.Attach();
        float seconds = 0;
        int runs = 0;
        int[] widths = { 1280, 1920, 1600 };
        var gameView = EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView"));
        var sizeIndex = gameView.GetType().GetProperty("selectedSizeIndex");
        int originalSize = (int)sizeIndex.GetValue(gameView);
        try
        {
            while (seconds < 1800f)
            {
                if (runs < widths.Length)
                {
                    int width = widths[runs];
                    StartScreenPresentationTests.SetGameViewSize(width, width * 9 / 16);
                    yield return CoreTestSupport.Await(() => Screen.width == width && Screen.height == width * 9 / 16);
                }
                var sample = new Audit(16 + runs * 2) { SessionRun = runs, Profile = profile };
                yield return PlayDirectedRoute(sample);
                GameplayRandom.End();
                Assert.That(sample.CombatSeconds, Is.Positive);
                seconds += sample.CombatSeconds;
                runs++;
                var upgrades = BunkerStationProgressionService.Instance;
                if (upgrades != null && upgrades.CanUpgrade(BunkerStationId.Weapon))
                    Assert.That(upgrades.TryUpgrade(BunkerStationId.Weapon), Is.True);
                yield return null;
                long managed = System.GC.GetTotalMemory(true);
                long allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                Debug.Log($"[DemoSoak] run={runs} total={seconds:F1} managed={managed} allocated={allocated} objects={Resources.FindObjectsOfTypeAll<GameObject>().Length} gold={CurrencyManager.Instance.TotalGold} cores={CurrencyManager.Instance.TotalCores} armory={BunkerStationProgressionService.GetStoredLevel(BunkerStationId.Weapon)}");
                Assert.That(Object.FindObjectsByType<RunStateManager>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
                Assert.That(Object.FindObjectsByType<RunFlowController>(FindObjectsSortMode.None), Is.Empty);
                Assert.That(Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None), Is.Empty);
                Assert.That(Time.timeScale, Is.Positive);
            }
        }
        finally { sizeIndex.SetValue(gameView, originalSize); }
    }

    private sealed class Audit
    {
        public int SessionRun = -1;
        public bool Profile;
        public float CombatSeconds;
        public int Frames;
        public float WindowSeconds;
        public readonly int Index;
        public int Seed => 49 + Index / 2 * 17;
        public bool FixedAim => Index % 2 == 1;
        public bool LongRoute => Index / 2 % 2 != 0;
        public TelekineticPart Focus => SessionRun >= 0 && SessionRun % 3 == 2 ? TelekineticPart.Sniper : (Index / 4 % 4) switch
        {
            0 => TelekineticPart.Pistol,
            1 => TelekineticPart.Shotgun,
            2 => TelekineticPart.Sniper,
            _ => TelekineticPart.FR
        };
        public int MaxWeapon = 1, MaxModule, Merges, Offers;
        public float PhaseStart = -1;
        public Audit(int index) => Index = index;
        public void Note(string line) => Debug.Log($"[DemoAudit] {Index} {line}");
        public int Score(TelekineticBuild build, UpgradeData card) =>
            card is OrbitalRewardData orbital && OrbitalRewardProvider.GetRigPart(orbital.RewardKind) == Focus
            && build.Items.Concat(build.Reserve).Where(p => p.Kind == Focus).Sum(p => 1 << (p.Level - 1)) < 4
                ? 3000 : PartScore(build, card);

        public void Combine(TelekineticRig rig)
        {
            var build = rig.Build;
            // Do not dismantle a working board. First use a spare, then compact the reserve.
            for (int level = 1; level <= 2; level++)
            foreach (var donor in build.Reserve.Where(p => p.Level == level).ToArray())
            {
                if (!build.Reserve.Contains(donor)) continue;
                var keep = build.Items.Concat(build.Reserve).FirstOrDefault(p =>
                    p != donor && p.Kind == donor.Kind && p.Level == level);
                if (keep != null && rig.Merge(keep, donor))
                {
                    Merges++;
                    if (keep.IsWeapon) MaxWeapon = Mathf.Max(MaxWeapon, keep.Level);
                    else MaxModule = Mathf.Max(MaxModule, keep.Level);
                    Note($"merge={keep.Kind}.{keep.Level}");
                }
            }
        }
    }

    private static IEnumerator PlayDirectedRoute(Audit audit = null)
    {
        GameplayRandom.Begin(audit?.Seed ?? 49);
        audit?.Note($"seed={audit.Seed} fixed={audit.FixedAim} focus={audit.Focus} longer={audit.LongRoute}");
        if (audit == null || audit.SessionRun <= 0)
        {
            Object.FindFirstObjectByType<StartScreenController>().Begin();
            yield return AwaitBunker();
        }
        if (audit is { SessionRun: >= 0 and < 3 })
        {
            LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
            yield return Capture("bunker-" + Screen.width);
        }
        if (audit == null) Assert.That(PermanentGridProgression.TryPurchase(CurrencyManager.Instance, new Vector2Int(2, 0), 50), Is.True);
        string mask = PermanentGridProgression.ReadMask();
        int gold = CurrencyManager.Instance.TotalGold;
        yield return Launch();
        var run = RunStateManager.Instance;
        int id = run.RunId;
        int rewardCount = 0, optionalBuilds = 0, victoryCount = 0, goldAtVictory = -1;
        RunFlowController.DebugVictoryConfirmed += OnVictory;
        void OnVictory() { victoryCount++; goldAtVictory = CurrencyManager.Instance.TotalGold; }
        try
        {
            for (int sector = 1; sector <= RunRoute.FinalSector; sector++)
            {
                int before = rewardCount;
                var node = run.CurrentSector.RouteNode;
                var player = Object.FindFirstObjectByType<CharacterSpawner>();
                var station = player.Station;
                var rig = station.Rig;
                if (audit != null && sector == 1)
                {
                    Assert.That(rig.Build.Reserve, Is.Empty);
                    Assert.That(rig.Build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
                }
                var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
                var health = player.SpawnedPlayer.GetComponent<PlayerHealth>();
                var flow = RunFlowController.Instance;
                var manager = UpgradeManager.Instance;
                var events = Object.FindFirstObjectByType<WorldEventSpawner>();
                Assert.That(rig.Build.PermanentField, Is.EqualTo(mask));
                using (var bot = new BotController(movement, GameplayAreaService.Instance))
                {
                    bool measureLateCombat = audit?.Profile == true && sector >= 4;
                    float deadline = Time.realtimeSinceStartup + (measureLateCombat ? 300f : 105f);
                    float nextThink = 0f, sectorStarted = Time.time;
                    float lastHp = health.CurrentHealth, lastBossHp = -1f, lastElapsed = 0f, lastPressure = 0f;
                    int lastInstalled = 0, lastReserve = 0;
                    bool requestShift = false;
                    station.LabShiftInput = (_, _, _) => requestShift;
                    while (Time.realtimeSinceStartup < deadline && health != null && !health.IsDead && flow != null && !flow.IsVictoryConfirmed && victoryCount == 0)
                    {
                        lastHp = health.CurrentHealth;
                        lastElapsed = flow.SectorElapsedTime;
                        lastPressure = run.ThreatValue;
                        lastInstalled = rig.Build.Items.Count;
                        lastReserve = rig.Build.Reserve.Count;
                        if (flow.FinalBoss != null)
                        {
                            lastBossHp = flow.FinalBoss.CurrentHealth;
                            if (audit != null && audit.PhaseStart < 0 && flow.FinalBoss.GetComponent<BossRocketAttack>().SecondPhase)
                                audit.PhaseStart = Time.time;
                        }
                        if (manager.IsChoosingUpgrade && manager.DebugCurrentChoices.Count > 0)
                        {
                            requestShift = false;
                            bot.Pause("Choosing build");
                            if (audit is { SessionRun: >= 0 and < 3 } && rewardCount == 0)
                            {
                                yield return new WaitForSecondsRealtime(.55f);
                                yield return Capture("reward-" + Screen.width);
                            }
                            int oldCount = rig.Build.Items.Count + rig.Build.Reserve.Count;
                            var cards = manager.DebugCurrentChoices.ToArray();
                            int selected = Enumerable.Range(0, cards.Length).OrderByDescending(i => audit?.Score(rig.Build, cards[i]) ?? PartScore(rig.Build, cards[i])).First();
                            if (audit != null)
                            {
                                var offered = cards.OfType<OrbitalRewardData>().Select(c => OrbitalRewardProvider.GetRigPart(c.RewardKind)).ToArray();
                                if (offered.Contains(audit.Focus)) audit.Offers++;
                                audit.Note($"S{sector} t={lastElapsed:F1} cards={string.Join(",", offered)} pick={selected}");
                            }
                            if (manager.DebugSelectCurrentChoice(selected))
                            {
                                yield return null;
                                if (audit != null && health.IsDead)
                                {
                                    rewardCount++;
                                    break;
                                }
                                Assert.That(rig.Editing, Is.False, "Normal reward must not force Tab.");
                                Assert.That(rig.Build.Items.Count + rig.Build.Reserve.Count, Is.EqualTo(oldCount + 1));
                                rewardCount++;
                                if ((audit != null || rig.Build.Reserve.Any(part => FindPlacement(rig.Build, part.Kind).HasValue)) &&
                                    station.InputOwner.TryToggleConstructor())
                                {
                                    optionalBuilds++;
                                    audit?.Combine(rig);
                                    foreach (var part in rig.Build.Reserve.OrderByDescending(p => PartPreference(rig.Build, p.Kind)).ToArray())
                                    {
                                        var place = FindPlacement(rig.Build, part.Kind);
                                        if (place.HasValue) Assert.That(rig.Place(part.Kind, place.Value.cell, place.Value.turns), Is.True);
                                    }
                                    AssertDirectedCacheEquivalent(rig);
                                    Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
                                }
                            }
                        }
                        if (flow.IsLevelCompleted && manager.IsRewardQueueIdle && sector < RunRoute.FinalSector && Object.FindFirstObjectByType<LevelChoiceManager>() is { IsChoosing: true }) break;
                        if (!manager.IsRewardQueueIdle || SceneTransitionOverlay.IsTransitioning || Time.timeScale <= 0f)
                        { requestShift = false; bot.Pause("Waiting for UI"); yield return null; continue; }

                        if (flow.Phase is RunPhase.NormalSector or RunPhase.FinalBossCombat)
                        {
                            if (!station.BulletTime.IsActive && station.InputOwner.BulletTimeBlend < .001f)
                                Time.timeScale = measureLateCombat ? 1f : (audit == null ? 4f : 6f);
                            if (audit is { SessionRun: >= 0 })
                            {
                                audit.CombatSeconds += Time.deltaTime;
                                if (audit.SessionRun < 3 && sector == 1 && audit.WindowSeconds < 6f)
                                {
                                    Time.timeScale = 1f;
                                    audit.Frames++;
                                    audit.WindowSeconds += Time.unscaledDeltaTime;
                                    if (audit.WindowSeconds >= 6f)
                                    {
                                        Debug.Log($"[DemoPerf] {Screen.width}x{Screen.height} editor frames={audit.Frames} dt={audit.WindowSeconds:F2} fps={audit.Frames / audit.WindowSeconds:F1}");
                                        yield return Capture("combat-" + Screen.width);
                                    }
                                }
                            }
                            var origin = player.SpawnedPlayer.transform.position;
                            if (audit?.FixedAim == true)
                                station.TestRigAimWorld = (Vector2)origin + Vector2.right * 6;
                            else
                            {
                                var relay = !flow.IsExitUnlocked && health.CurrentHealth > health.MaxHealth * .65f
                                    ? ActiveRelay(events) : null;
                                if (relay != null) station.TestRigAimWorld = relay.ActiveNode.transform.position;
                                else
                                {
                                    var target = flow.FinalBoss != null && !flow.FinalBoss.IsDead
                                        ? flow.FinalBoss : ClosestLivingEnemy(origin);
                                    if (target != null) station.TestRigAimWorld = target.transform.position;
                                }
                            }
                            if (Time.time >= nextThink)
                            {
                                nextThink = Time.time + .12f;
                                bot.ObserveGoldenProjectiles();
                                var position = (Vector2)player.SpawnedPlayer.transform.position;
                                bool danger = Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None)
                                    .Any(p => p != null && ((Vector2)p.transform.position - position).sqrMagnitude < 16f);
                                if (flow.FinalBoss != null && ((Vector2)flow.FinalBoss.transform.position - position).sqrMagnitude < 25f) danger = true;
                                requestShift = danger && (station.BulletTime.IsActive ? station.BulletTime.Energy > .02f : station.BulletTime.Energy > .35f);
                                if (flow.FinalBoss != null || (!flow.IsExitUnlocked && health.CurrentHealth > health.MaxHealth * .65f))
                                    bot.TickGoldenPath(Time.time - sectorStarted, flow.FinalBoss, events, station.State, 6.5f);
                                else bot.TickDirectedSurvival(Time.time - sectorStarted);
                            }
                        }
                        else { requestShift = false; bot.Pause("Transition"); }
                        yield return null;
                    }
                    requestShift = false;
                    if (station != null) { station.TestRigAimWorld = null; station.LabShiftInput = null; station.InputOwner?.ReleaseBulletTime(); station.BulletTime.Release(); }
                    if (health == null || !health.IsDead) Time.timeScale = 1f;
                    Debug.Log($"[LiveRoute] S{sector}: hp={lastHp:F1}, elapsed={lastElapsed:F1}, pressure={lastPressure:F1}, bossHP={lastBossHp:F1}, kills={run.GetCurrentRunKills()}, parts={lastInstalled}/{lastReserve}, rewards={rewardCount}, victory={victoryCount}, bot={bot.State}");
                    if (audit != null)
                    {
                        bool died = health != null && health.IsDead;
                        float phase = audit.PhaseStart < 0 ? 0 : Time.time - audit.PhaseStart;
                        audit.Note($"sector={sector} duration={node.DurationSeconds} end={lastElapsed:F1} hp={(died ? 0 : lastHp):F1} kills={run.GetCurrentRunKills()} rewards={rewardCount-before} offers={audit.Offers} merges={audit.Merges} weapon={audit.MaxWeapon} module={audit.MaxModule} phase={phase:F2} boss={lastBossHp:F1} win={victoryCount} dead={died}");
                        if (died)
                        {
                            var death = Object.FindFirstObjectByType<DeathResultPresentation>();
                            yield return CoreTestSupport.Await(() => Field<RectTransform>(death, "window").gameObject.activeInHierarchy);
                            Click(Field<Button>(death, "bunkerButton"));
                            yield return AwaitBunker();
                            audit.Note("returned=death");
                            yield break;
                        }
                    }
                    if (sector == RunRoute.FinalSector)
                        Assert.That(victoryCount, Is.EqualTo(1), $"Boss was not defeated; last HP={lastHp:F1}, boss HP={lastBossHp:F1}.");
                    else
                    {
                        Assert.That(health != null && !health.IsDead, Is.True, $"Live route died in sector {sector} after {lastElapsed:F1}s.");
                        Assert.That(flow.IsLevelCompleted, Is.True, $"Bot did not reach physical exit in sector {sector}.");
                    }
                }
                if (sector < RunRoute.FinalSector) Assert.That(run.CompletedLevels, Is.EqualTo(sector));
                if (sector < RunRoute.FinalSector)
                {
                    yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<LevelChoiceManager>() is { IsChoosing: true });
                    yield return EnterSector(node.Next.OrderBy(n => audit?.LongRoute == true ? -n.DurationSeconds : n.DurationSeconds).First());
                }
            }
        }
        finally { Time.timeScale = 1f; RunFlowController.DebugVictoryConfirmed -= OnVictory; }
        Assert.That(victoryCount, Is.EqualTo(1));
        Assert.That(optionalBuilds, Is.GreaterThan(0));
        Assert.That(rewardCount, Is.GreaterThanOrEqualTo(5));
        yield return AwaitBunker();
        var presenter = Object.FindFirstObjectByType<BunkerRunSummaryPresenter>();
        yield return CoreTestSupport.Await(() => Field<RunSummary>(presenter, "displayedSummary") != null);
        var summary = Field<RunSummary>(presenter, "displayedSummary");
        Assert.That(summary.EndReason, Is.EqualTo(RunEndReason.Victory));
        Assert.That(summary.CompletedLevels, Is.EqualTo(RunRoute.FinalSector));
        Assert.That(summary.GridUnlockedCells, Is.EqualTo(audit == null ? 9 : 8));
        Assert.That(goldAtVictory, Is.GreaterThanOrEqualTo(gold)); Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(goldAtVictory + summary.GoldEarned));
        Assert.That(run.EndRun(RunEndReason.Victory, id), Is.Null);
        if (audit != null)
        {
            audit.Note($"returned=victory gold={summary.GoldEarned} cores={summary.Cores.Total}");
            yield break;
        }
        yield return Launch();
        Assert.That(run.ThreatValue, Is.Zero.Within(.1f));
        Assert.That(run.OrbitalStationState.Telekinetic.PermanentField, Is.EqualTo(mask));
        Assert.That(run.OrbitalStationState.Telekinetic.Reserve, Is.Empty);
        Debug.Log($"[LiveRoute] Victory: rewards={rewardCount}, optional builds={optionalBuilds}, gold={summary.GoldEarned}");
    }

    private static OrbitalRelayEvent ActiveRelay(WorldEventSpawner events)
    {
        if (events == null) return null;
        var active = events.SpawnedEvents;
        for (int i = 0; i < active.Count; i++)
            if (active[i] is OrbitalRelayEvent relay && relay != null &&
                relay.IsStarted && !relay.IsCompleted && relay.ActiveNode != null) return relay;
        return null;
    }

    private static EnemyHealth ClosestLivingEnemy(Vector3 origin)
    {
        EnemyHealth result = null;
        float best = float.PositiveInfinity;
        foreach (var enemy in EnemyHealth.ActiveInstances)
        {
            if (enemy == null || enemy.IsDead) continue;
            float distance = (enemy.transform.position - origin).sqrMagnitude;
            if (distance >= best) continue; // keep the first candidate on ties
            best = distance;
            result = enemy;
        }
        return result;
    }

    private static int PartPreference(TelekineticBuild build, TelekineticPart kind)
    {
        int weapons = build.Items.Count(item => item.IsWeapon);
        return kind switch
        {
            TelekineticPart.Sniper => weapons < 3 ? 110 : 30,
            TelekineticPart.Pistol => weapons < 3 ? 100 : 30,
            TelekineticPart.Shotgun => weapons < 3 ? 90 : 30,
            TelekineticPart.FR => 85,
            TelekineticPart.DMG => 80,
            TelekineticPart.Pierce => 65,
            TelekineticPart.Crit => 60,
            _ => 40
        };
    }

    internal static void AssertDirectedCacheEquivalent(TelekineticRig rig)
    {
        var field = typeof(TelekineticRig).GetField("cachedConnectionsLayout", BindingFlags.NonPublic | BindingFlags.Instance);
        var evaluate = typeof(TelekineticRig).GetMethod("ActiveModifiers", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.That(field, Is.Not.Null);
        Assert.That(evaluate, Is.Not.Null);
        var active = field.GetValue(rig);
        Assert.That(active, Is.SameAs(rig.Build), "The committed layout must use the structural cache.");
        try
        {
            foreach (var weapon in rig.Build.Items.Where(item => item.IsWeapon))
            {
                var cached = evaluate.Invoke(rig, new object[] { weapon, rig.Build });
                float rate = rig.RateFactor(weapon);
                field.SetValue(rig, null); // Compare the unchanged board with the existing uncached evaluator.
                var direct = evaluate.Invoke(rig, new object[] { weapon, rig.Build });
                Assert.That(rig.RateFactor(weapon), Is.EqualTo(rate).Within(.00001f), $"FR {weapon.Id}");
                foreach (var modifier in cached.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var a = modifier.GetValue(cached);
                    var b = modifier.GetValue(direct);
                    if (a is float value) Assert.That((float)b, Is.EqualTo(value).Within(.00001f), modifier.Name);
                    else Assert.That(b, Is.EqualTo(a), modifier.Name);
                }
                field.SetValue(rig, active);
            }
        }
        finally { field.SetValue(rig, active); }
    }

    internal static int PartScore(TelekineticBuild build, UpgradeData card)
    {
        if (card is not OrbitalRewardData orbital || OrbitalRewardProvider.GetRigPart(orbital.RewardKind) is not TelekineticPart kind)
            return -1;
        return PartPreference(build, kind) + (FindPlacement(build, kind).HasValue ? 1000 : 0);
    }

    internal static (Vector2Int cell, int turns)? FindPlacement(TelekineticBuild build, TelekineticPart kind)
    {
        int best = int.MinValue;
        (Vector2Int cell, int turns)? result = null;
        bool weapon = kind is TelekineticPart.Pistol or TelekineticPart.Sniper or TelekineticPart.Shotgun;
        for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) for (int turns = 0; turns < 4; turns++)
        {
            var cell = new Vector2Int(x, y);
            if (!build.CanPlace(kind, cell, turns)) continue;
            var occupied = TelekineticItem.Shape(kind).Select(offset => cell + TelekineticItem.RotateOffset(offset, turns)).ToArray();
            int adjacent = build.Items.Count(item => item.IsWeapon != weapon &&
                item.Footprint.Any(offset => occupied.Any(p =>
                {
                    var q = item.Position + TelekineticItem.RotateOffset(offset, item.QuarterTurns);
                    return Mathf.Abs(p.x - q.x) + Mathf.Abs(p.y - q.y) == 1;
                })));
            int score = adjacent * 100 + (weapon ? x * 10 - Mathf.Abs(y) * 5 : -Mathf.Abs(x) - Mathf.Abs(y));
            if (score <= best) continue;
            best = score; result = (cell, turns);
        }
        return result;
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
        Assert.That(Object.FindFirstObjectByType<BunkerTrialRoom>().enabled, Is.False,
            "The range must stay closed before the first surface attempt.");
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
        var discoveryMap = MetaProgressionManager.Instance.SurfaceMap;
        var expectedRoutes = victory ? discoveryMap.Definition.Find(config.SectorId).Neighbours
            .Where(next => discoveryMap.GetStatus(next) == SurfaceSectorStatus.Locked && !discoveryMap.Definition.Find(next).IsEscapeFinal).ToArray()
            : System.Array.Empty<string>();
        if (reason == RunEndReason.ReturnedToBunker)
            AdvanceSceneClock(45f - run.GetCurrentRunTime());
        int completed = victory ? RunRoute.FinalSector : 1;
        for (int sector = 1; sector <= completed; ++sector)
        {
            var node = run.CurrentSector.RouteNode;
            Assert.That(node.SectorNumber, Is.EqualTo(sector));
            var relays = Object.FindFirstObjectByType<WorldEventSpawner>().SpawnedEvents.OfType<OrbitalRelayEvent>().ToArray();
            int intercepts = relays.Count(relay => relay.Snapshot.Intercept);
            bool experiment = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-relayAim") >= 0;
            int expected = experiment && sector is >= 2 and <= 4 && relays.Length > 0 ? 1 : 0;
            Assert.That(intercepts, Is.EqualTo(expected), $"Sector {sector} relay mix");
            Assert.That(relays.All(relay => !relay.IsStarted), Is.True, "Walking past cannot start a relay.");
            Debug.Log($"[RelayMix] sector={sector} ordinary={relays.Length - intercepts} intercept={intercepts}");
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
            {
                yield return CoreTestSupport.Await(() => RunFlowController.Instance.Phase == RunPhase.FinalBossIntro);
                var events = Object.FindFirstObjectByType<WorldEventSpawner>();
                Assert.That(events.SpawnedEvents, Is.Empty, "No launch prompts during the Guardian intro.");
                Assert.That(events.ActiveEvent, Is.Null);
                Assert.That(events.EventPrefabs.Any(events.IsEventPrefabEnabled), Is.False, "Site retries must stop.");
                var protectedPlayer = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>();
                float before = protectedPlayer.CurrentHealth;
                Assert.That(protectedPlayer.TakeDamage(10, Vector2.left), Is.False);
                Assert.That(protectedPlayer.CurrentHealth, Is.EqualTo(before));
                yield return CoreTestSupport.Await(() => RunFlowController.Instance.Phase == RunPhase.FinalBossCombat);
                Assert.That(events.SpawnedEvents, Is.Empty);
                Assert.That(Object.FindObjectsByType<WorldEvent>(FindObjectsSortMode.None), Is.Empty,
                    "Unregistered activation areas must not remain on the field.");
                Debug.Log("[GuardianArena] No active objectives, retry prefabs or launch areas.");
            }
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
        if (reason == RunEndReason.ReturnedToBunker)
            CheckRewardAcrossScenes(run);
        int expectedGold = run.GetCurrentGoldReward(reason);
        Assert.That(expectedGold, Is.Positive);
        if (victory)
        {
            var boss = RunFlowController.Instance.FinalBoss;
            Assert.That(boss != null && boss.IsBoss && !boss.IsDead, Is.True);
            yield return null;
            var markers = Object.FindObjectsByType<WorldEventMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var bossMarker = markers.SingleOrDefault(marker => Field<Transform>(marker, "target") == boss.transform);
            Assert.That(bossMarker != null, Is.True, "Guardian must have its own direction marker.");
            var label = Field<TextMeshProUGUI>(bossMarker, "labelText");
            var camera = Camera.main;
            var viewport = camera.WorldToViewportPoint(boss.transform.position);
            Assert.That(viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f, Is.True, "Boss spawn is offscreen.");
            Assert.That(MarkerVisible(bossMarker), Is.True);
            Assert.That(markers.Where(marker => marker != bossMarker).All(marker => !MarkerVisible(marker)), Is.True, "Secondary event markers must not compete with the Guardian.");
            var localization = LocalizationService.Instance;
            var originalLanguage = localization.CurrentLanguage;
            foreach (var language in new[] { GameLanguage.English, GameLanguage.Russian })
            {
                localization.SetLanguage(language);
                Assert.That(label.text, Is.EqualTo(localization.Get(boss.BossName)));
                yield return Capture($"boss-marker-{language}");
            }
            localization.SetLanguage(originalLanguage);
            // Exercise the real viewport transition independently from rigidbody movement and camera follow.
            var oldCameraPosition = camera.transform.position;
            var updateMarker = typeof(WorldEventMarker).GetMethod("UpdateMarker", BindingFlags.NonPublic | BindingFlags.Instance);
            camera.transform.position = new Vector3(boss.transform.position.x, boss.transform.position.y, oldCameraPosition.z);
            updateMarker.Invoke(bossMarker, null);
            Assert.That(MarkerVisible(bossMarker), Is.False, "No direction marker for a visible boss.");
            Assert.That(bossMarker.gameObject.activeInHierarchy, Is.True, "Hidden marker must keep updating.");
            camera.transform.position = oldCameraPosition;
            updateMarker.Invoke(bossMarker, null);
            Assert.That(MarkerVisible(bossMarker), Is.True, "Direction marker reappears when boss leaves the viewport.");
            float oldScale = Time.timeScale;
            Time.timeScale = 0f;
            yield return null;
            yield return null;
            Assert.That(MarkerVisible(bossMarker), Is.False, "No boss marker while paused.");
            Time.timeScale = oldScale;
            yield return Capture("boss");
            var feedback = boss.GetComponent<EnemyHealthPresentation>();
            Assert.That(feedback, Is.Not.Null);
            foreach (string field in new[] { "damagePopupPool", "bloodHitPool" })
                Assert.That(Field<SimplePrefabPool>(feedback, field), Is.Not.Null, "Guardian is missing " + field);
            var attack = boss.GetComponent<BossRocketAttack>();
            Assert.That(attack.SecondPhase, Is.False);
            boss.TakeDamage(boss.CurrentHealth - boss.MaxHealth * .72f, boss.transform.position);
            // The editor runner advances the game independently of the test iterator.
            yield return CoreTestSupport.Await(() => Field<float>(attack, "raisedFor") >= .65f);
            Assert.That(attack.SecondPhase, Is.False);
            Assert.That(attack.State, Is.EqualTo(BossRocketAttack.AttackState.Chasing));
            Assert.That(attack.PendingRocketCount, Is.Zero, "A lifted weapon is not a launch.");
            Assert.That(boss.GetComponent<EnemyChaseMovement>().IsAttackPaused, Is.False);
            var mover = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
            var previousDirection = mover.DirectionalInputFilter;
            mover.DirectionalInputFilter = _ => Vector2.right;
            float thresholdAt = Time.time;
            boss.TakeDamage(boss.CurrentHealth - boss.MaxHealth * .49f, boss.transform.position);
            yield return CoreTestSupport.Await(() => attack.SecondPhase);
            Assert.That(attack.IsBurstActive, Is.True, "Start preparing without the old chase cooldown.");
            yield return CoreTestSupport.Await(() => attack.PendingRocketCount > 0);
            mover.DirectionalInputFilter = previousDirection;
            var phaseWarnings = Object.FindObjectsByType<PixelWeatherParticles>(FindObjectsSortMode.None);
            Debug.Log($"[Lead42] step={mover.MeasuredVelocity:F2} physics={mover.GetComponent<Rigidbody2D>().linearVelocity:F2} lead={phaseWarnings.Count(w => w.IsLeadWarning)}");
            Assert.That(phaseWarnings.Any(w => w.IsLeadWarning), "The moving target must have a distinct lead marker.");
            float response = Time.time - thresholdAt;
            Debug.Log($"[Guardian42] threshold to launch {response:F3}s");
            Assert.That(response, Is.LessThan(attack.PreAttackDuration), "Do not replay an already visible wind-up.");
            yield return Capture("guardian-phase-two");
            Assert.That(attack.PendingRocketCount, Is.GreaterThanOrEqualTo(2));
            boss.TakeDamage(boss.CurrentHealth * 2f, boss.transform.position);
            Assert.That(MarkerVisible(bossMarker), Is.False, "Defeated boss marker must hide immediately.");
            Assert.That(RunFlowController.Instance.IsVictoryConfirmed, Is.True);
            Assert.That(attack.PendingRocketCount, Is.Zero);
            Assert.That(Object.FindObjectsByType<PixelWeatherParticles>(FindObjectsSortMode.None)
                .Any(w => w.IsLeadWarning), Is.False, "No lead warning after victory.");
            var view = Object.FindFirstObjectByType<RunMessageView>();
            Assert.That(Field<string>(view, "displayedTitleKey"), Is.EqualTo("guardian.defeated"));
            var resultText = Field<TextMeshProUGUI>(view, "titleText");
            float showAt = Time.unscaledTime;
            yield return CoreTestSupport.Await(() => Time.unscaledTime >= showAt + .22f);
            Assert.That(resultText.text, Is.EqualTo(localization.Get("guardian.defeated")));
            Assert.That(resultText.canvasRenderer.GetInheritedAlpha(), Is.GreaterThan(.85f),
                "Victory should remain visible while the normal HUD is hidden.");
            yield return Capture("guardian-defeated");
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
            var deathWindow = Field<RectTransform>(death, "window");
            var backdrop = Field<Image>(death, "backdrop");
            var corpse = health.GetComponent<CharacterMovement2D>().VisualRoot;
            var initialRotation = corpse.localRotation;
            Assert.That(deathWindow.gameObject.activeSelf, Is.False, "Show collapse before the results.");
            Assert.That(backdrop.color.a, Is.LessThan(.05f));
            yield return new WaitForSecondsRealtime(.22f);
            Assert.That(Quaternion.Angle(initialRotation, corpse.localRotation), Is.GreaterThan(15f));
            Assert.That(corpse.GetComponentsInChildren<SpriteRenderer>(true).Any(sprite => sprite.enabled && sprite.gameObject.activeInHierarchy && sprite.sprite != null), Is.True, "Collapse must render the actual character, not an invisible transform.");
            yield return Capture("death-collapse");
            yield return CoreTestSupport.Await(() => deathWindow.gameObject.activeInHierarchy);
            Assert.That(backdrop.color.a, Is.GreaterThan(.5f));
            var coreReceipt = Field<ExpeditionCoreSummaryView>(death, "coreRewards").GetComponentInChildren<TMP_Text>(true);
            Assert.That(coreReceipt.color.grayscale, Is.GreaterThan(.6f), "Receipt text must contrast with the new dark screen.");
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
                var tip = Field<TMP_Text>(death, "comment");
                tip.ForceMeshUpdate();
                Assert.That(tip.text, Is.EqualTo(localization.Get("retry.merge")));
                Assert.That(tip.isTextOverflowing, Is.False);
                var frame = deathWindow.Find("Body/StatsFrame").GetComponent<Image>();
                Assert.That(frame.enabled && !frame.raycastTarget && frame.sprite != null, Is.True);
                Canvas.ForceUpdateCanvases();
                var panel = frame.rectTransform;
                foreach (var entry in new[] { "time", "kills", "level", "gold", "rings", "modules", "core", "coreRewards" })
                {
                    var item = Field<Component>(death, entry);
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(panel, item.transform);
                    Assert.That(panel.rect.Contains(bounds.min) && panel.rect.Contains(bounds.max), Is.True, entry);
                }
                var receipt = coreReceipt.text;
                var longest = new[] { "task.hunter.title", "task.survivor.title", "task.traveller.title" }
                    .Select(key => localization.Get(key)).OrderByDescending(name => coreReceipt.GetPreferredValues(name).x).First();
                coreReceipt.text = SurfaceMapBriefing.Format("expedition.summary", longest, 12, 12, 12, 36);
                coreReceipt.ForceMeshUpdate();
                Assert.That(coreReceipt.isTextOverflowing, Is.False, longest);
                Assert.That(coreReceipt.textInfo.lineCount, Is.EqualTo(4));
                coreReceipt.text = receipt;
                coreReceipt.ForceMeshUpdate();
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
        var access = Object.FindObjectsByType<BunkerRoomAccess>(FindObjectsSortMode.None)
            .Single(room => room.RoomId == BunkerRoomId.Trial);
        Assert.That(access.Unlocked && Field<BunkerGateVisual>(access, "gate").IsUnlocked, Is.True);
        var range = Object.FindFirstObjectByType<BunkerTrialRoom>();
        Assert.That(range.isActiveAndEnabled, Is.True);
        Assert.That(Field<TMPro.TMP_Text>(range, "roomLabel").isActiveAndEnabled, Is.True);
        Debug.Log($"[Range42] Unlocked after {reason}.");
        Assert.That(station == null && power == null, Is.True, "Previous combat objects survived unloading MVP.");
        var agents = (System.Collections.Generic.List<EnemyMovement>)typeof(CrowdSteeringRuntime)
            .GetField("agents", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Assert.That(agents.Any(agent => agent == null), Is.False,
            "A destroyed movement component can retain its entire unloaded sector through a projectile pool.");
        Assert.That(run.CurrentSector, Is.Null);
        Assert.That(run.Expedition, Is.Null);
        Assert.That(run.OrbitalStationState, Is.Null);
        Assert.That(run.AnomalyInventory.IsEmpty, Is.True);

        var presenter = Object.FindFirstObjectByType<BunkerRunSummaryPresenter>();
        yield return CoreTestSupport.Await(() => Field<RunSummary>(presenter, "displayedSummary") != null);
        var summary = Field<RunSummary>(presenter, "displayedSummary");
        Assert.That(summary.EndReason, Is.EqualTo(reason));
        Assert.That(Field<RunSummary>(BunkerContext.Instance, "ReturnSummary"), Is.SameAs(summary),
            "Residents should see the result already consumed by the summary UI.");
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
        if (victory)
        {
            var labels = notification.GetComponentsInChildren<TMP_Text>();
            Assert.That(labels.Single(label => label.name == "RunStats").text, Does.Contain(summary.Kills.ToString()));
            Assert.That(labels.Single(label => label.name == "Loadout").text, Does.Contain(" I"));
            Assert.That(labels.Single(label => label.name == "GoldEarned").text,
                Is.EqualTo(string.Format(LocalizationService.Instance.Get("win.loot"), expectedGold, summary.Cores.Total)));
        }
        else Assert.That(notification.GetComponentsInChildren<TMP_Text>().Select(text => text.text), Does.Contain(displayedGold));
        if (victory && MetaProgressionManager.Instance.HasEscapeProtocol)
            Assert.That(Field<TextMeshProUGUI>(presenter, "displayedTitle").text,
                Is.EqualTo(LocalizationService.Instance.Get("bunker.summary_completed")),
                "An ordinary Guardian win does not fund the core project; do not announce legacy access as project progress.");
        var discovery = notification.GetComponentsInChildren<TMP_Text>().SingleOrDefault(text => text.name == "RouteDiscovery");
        if (expectedRoutes.Length > 0)
        {
            Assert.That(discovery, Is.Not.Null, "A real first clear should announce the newly accessible route.");
            Assert.That(discovery.text, Is.EqualTo(string.Format(LocalizationService.Instance.Get("bunker.summary_discovery"), string.Join(", ", expectedRoutes))));
            foreach (var route in expectedRoutes) Assert.That(discoveryMap.GetStatus(route), Is.EqualTo(SurfaceSectorStatus.Available));
        }
        else Assert.That(discovery, Is.Null, "No new route, no discovery notification.");
        gold += expectedGold;
        cores += summary.Cores.Total;
        AssertWallet(gold, cores);
        Assert.That(run.TryConsumeLastRunSummary(out _), Is.False);
        Assert.That(run.EndRun(reason, id), Is.Null);
        AssertWallet(gold, cores);
        if (victory) LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        yield return Capture("bunker-" + reason);
        if (victory)
        {
            Click(notification.transform.Find("Return").GetComponent<Button>());
            Assert.That(notification.gameObject.activeSelf, Is.False);
        }

        yield return Launch(expectedRoutes.FirstOrDefault());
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
        Assert.That(rig.ActiveSlows, Is.Zero);
        Assert.That(rig.EchoShots, Is.Zero);
        Assert.That(Time.timeScale, Is.Positive);
        AssertWallet(gold, cores);
        yield return Capture("next-" + reason);
    }

    private static void AdvanceSceneClock(float seconds)
    {
        Assert.That(seconds, Is.GreaterThanOrEqualTo(0f));
        typeof(RunStatsManager).GetMethod("AdvanceClock", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(RunStatsManager.Instance, new object[] { seconds });
    }

    // The second sector starts partway through a reward minute. Drive the actual
    // scene clock without kills, rendering delays or a minute-long wait.
    private static void CheckRewardAcrossScenes(RunStateManager run)
    {
        var stats = RunStatsManager.Instance;
        var counter = Field<HudIconNumber>(HUDManager.Instance, "goldCounter");
        var label = Field<TMPro.TMP_Text>(counter, "valueText");
        int updates = 0;
        void Changed() => updates++;
        stats.RewardRelevantStatsChanged += Changed;
        try
        {
            int before = run.GetCurrentGoldReward(RunEndReason.ReturnedToBunker);
            float next = (Mathf.Floor(run.GetCurrentRunTime() / 60f) + 1f) * 60f;
            Assert.That(run.AccumulatedRunTime, Is.Positive);
            AdvanceSceneClock(next - run.GetCurrentRunTime() - .05f);
            Assert.That(updates, Is.Zero);
            AdvanceSceneClock(.06f);
            int after = run.GetCurrentGoldReward(RunEndReason.ReturnedToBunker);
            Debug.Log($"[RewardClock] carried={run.AccumulatedRunTime:F2} local={stats.RunTime:F2} notifications={updates} hud={label.text} calculated={after}");
            Assert.That(after, Is.GreaterThan(before));
            Assert.That(label.text, Is.EqualTo(after.ToString()), "HUD missed a minute across two sectors.");
            AdvanceSceneClock(0f);
            AdvanceSceneClock(60.1f - stats.RunTime);
            Assert.That(updates, Is.EqualTo(1), "A scene-local minute cannot count the same reward twice.");
            int kills = run.GetCurrentRunKills();
            stats.AddKill(5f);
            Assert.That(updates, Is.EqualTo(2));
            var killCounter = Field<HudIconNumber>(HUDManager.Instance, "killsCounter");
            Assert.That(Field<TMPro.TMP_Text>(killCounter, "valueText").text, Is.EqualTo((kills + 1).ToString()));
            Assert.That(label.text, Is.EqualTo(run.GetCurrentGoldReward(RunEndReason.ReturnedToBunker).ToString()));
        }
        finally { stats.RewardRelevantStatsChanged -= Changed; }
    }

    private static IEnumerator AwaitBunker() => CoreTestSupport.Await(() =>
        SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
        !SceneTransitionOverlay.IsTransitioning && Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true });

    private static IEnumerator Launch(string preferredRoute = null)
    {
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>(
            "Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
        yield return null;
        var summaryPresenter = Object.FindFirstObjectByType<BunkerRunSummaryPresenter>();
        Assert.That(Field<RectTransform>(summaryPresenter, "notification").gameObject.activeSelf, Is.False,
            "Opening the route must dismiss the return notification rather than cover the new choices.");
        var graph = Field<RunRouteGraph>(starter, "surfaceGraph");
        var entry = preferredRoute == null ? graph.Entries.OrderBy(node => node.DurationSeconds).First()
            : graph.Entries.Single(node => ((SurfaceSectorDefinition)typeof(RouteNode).GetProperty("Expedition", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(node)).Id == preferredRoute);
        yield return EnterSector(entry);
    }

    private static IEnumerator EnterSector(RouteNode node)
    {
        var routeButton = GameObject.Find($"Route location {node.SectorNumber}-{node.Row + 1}").GetComponent<Button>();
        Click(routeButton);
        yield return null;
        if (node.SectorNumber == 1)
        {
            var entry = (SurfaceSectorDefinition)typeof(RouteNode).GetProperty("Expedition", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(node);
            Assert.That(entry, Is.Not.Null);
            var card = Object.FindFirstObjectByType<SurfaceRouteCard>();
            var title = Field<TMP_Text>(card, "title");
            var nodeLabel = Field<TMP_Text>(routeButton.GetComponentInParent<SurfaceRouteNode>(), "duration");
            var language = LocalizationService.Instance;
            var original = language.CurrentLanguage;
            try
            {
                foreach (var locale in new[] { GameLanguage.Russian, GameLanguage.English })
                {
                    language.SetLanguage(locale);
                    yield return null;
                    Assert.That(title.text, Does.Contain(entry.Id), "Selected route must match its actual unlocked expedition ID.");
                    Assert.That(nodeLabel.text, Does.Contain(entry.Id), "Entry badge must identify the route before launch.");
                    title.ForceMeshUpdate(); nodeLabel.ForceMeshUpdate();
                    Assert.That(title.isTextOverflowing, Is.False, locale + " route title");
                    Assert.That(nodeLabel.isTextOverflowing, Is.False, locale + " route badge");
                    Assert.That(nodeLabel.textInfo.lineCount, Is.EqualTo(1), locale + " route ID and time belong on one line");
                    yield return Capture("route-entry-" + locale);
                }
            }
            finally { language.SetLanguage(original); }
        }
        Click(GameObject.Find("Route confirm").GetComponent<Button>());
        yield return null;
        if (node.SectorNumber == 1)
        {
            var picker = Object.FindFirstObjectByType<ExpeditionTaskPicker>();
            CoreTestSupport.ChooseContract(picker);
            Click(picker.transform.Find("TaskPanel/Launch").GetComponent<Button>());
        }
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

    private static bool MarkerVisible(WorldEventMarker marker)
    {
        var root = Field<RectTransform>(marker, "markerRoot");
        return root.gameObject.activeInHierarchy && (!root.TryGetComponent<CanvasGroup>(out var group) || group.alpha > .001f);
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
