#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public sealed partial class TelekineticVisualCorrectionTests
{
    [Category("Core"), UnityTest, Timeout(240000)]
    public IEnumerator GravityOrbInMvp() => SpecialRun(AnomalyPowerType.GravityOrb);

    [Category("Core"), UnityTest, Timeout(240000)]
    public IEnumerator ArcNodeInMvp() => SpecialRun(AnomalyPowerType.ArcNode);

    [Category("Core"), UnityTest, Timeout(240000)]
    public IEnumerator RedBeamInMvp() => SpecialRun(AnomalyPowerType.RedBeam);

    private static IEnumerator SpecialRun(AnomalyPowerType power)
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        // Pin only the first draw. Events, qualification and all grants use the normal run.
        RunDevelopmentOverrides.SpecialPower = power;
        try { yield return StartExpedition(); }
        finally { RunDevelopmentOverrides.SpecialPower = null; }
        float oldStep = Time.captureDeltaTime;
        EnemyDebugAiFreeze.SetFrozen(true);
        try
        {
            Time.captureFramerate = 30;
            yield return ExercisePower(power);
        }
        finally
        {
            EnemyDebugAiFreeze.SetFrozen(false);
            Time.captureDeltaTime = oldStep;
        }
    }

    private static IEnumerator StartExpedition()
    {
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP" &&
            ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var run = RunStateManager.Instance;
        Assert.That(run.IsDevelopmentRun, Is.False);
        Assert.That(run.AnomalyInventory.IsEmpty, Is.True);
        Assert.That(Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponents<IAnomalyPowerRuntime>(), Is.Empty);
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
    }

    private static void CheckSlot(AnomalyPowerType power, int level)
    {
        var inventory = RunStateManager.Instance.AnomalyInventory;
        var actors = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponents<IAnomalyPowerRuntime>();
        Assert.That(inventory.Level, Is.EqualTo(level));
        Assert.That(actors.Length, Is.EqualTo(level == 0 ? 0 : 1));
        if (level == 0) return;
        Assert.That(inventory.CurrentItem.PowerType, Is.EqualTo(power));
        Assert.That(actors.Single().Type, Is.EqualTo(power));
        Assert.That(actors.Single().Level, Is.EqualTo(level));
        Assert.That(((Behaviour)actors.Single()).isActiveAndEnabled);
    }

    private static IEnumerator ExercisePower(AnomalyPowerType power)
    {
        var run = RunStateManager.Instance;
        for (int sector = 1; sector <= 4; sector++)
        {
            var player = Object.FindFirstObjectByType<CharacterSpawner>();
            var site = ProductionAnomalySite.ActiveSites.Single(s => s.IsSpecial);
            Assert.That(site.SpecialPower, Is.EqualTo(power));
            CheckSlot(power, sector - 1);
            var station = player.Station;
            station.Rig.AutoRotate = false;
            var build = station.Rig.Build;
            int radius = build.AvailableRadius;
            var manager = UpgradeManager.Instance;
            int committed = 0;
            manager.RewardCommitted += _ => committed++;
            var language = LocalizationService.Instance;
            language.SetLanguage(sector == 2 ? GameLanguage.English : GameLanguage.Russian);
            yield return Frames(4);
            var strip = Object.FindFirstObjectByType<HUDManager>().GetComponentsInChildren<TMP_Text>()
                .Single(t => t.name == "Power and progress");
            Assert.That(strip.text, Does.Contain("0/2").And.Contain(language.Get("site.power." + power)));
            Assert.That(strip.text, Does.Contain(sector == 4 ? language.Get("site.maxChoice") : TelekineticBuild.Roman(sector)));
            Assert.That(strip.isTextOverflowing, Is.False);
            if (sector == 1 || power == AnomalyPowerType.GravityOrb) yield return Capture("offer-" + power + "-" + sector);
            if (sector == 1)
            {
                yield return PlayRelay(site, false);
                Assert.That(site.CompletedMainEvents, Is.Zero);
                Assert.That(committed, Is.Zero);
                CheckSlot(power, 0);
            }
            for (int pass = 1; pass <= 2; pass++)
            {
                bool exiting = sector == 4 && pass == 2;
                yield return PlayRelay(site, true, exiting);
                Assert.That(site.CompletedMainEvents, Is.EqualTo(pass));
                Assert.That(site.IsCompleted, Is.EqualTo(pass == 2));
                CheckSlot(power, sector - 1);
                int cards = exiting ? 2 : 1;
                for (int i = 0; i < cards; i++)
                {
                    Assert.That(manager.IsChoosingUpgrade);
                    Assert.That(manager.DebugCurrentChoices, Has.Count.EqualTo(3));
                    Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
                    if (station.RewardFlow.IsAwaitingConstructor)
                    {
                        CheckSlot(power, sector - 1);
                        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
                    }
                }
                Assert.That(committed, Is.EqualTo(pass + cards - 1));
                Assert.That(build.AvailableRadius, Is.EqualTo(radius));
                CheckSlot(power, pass == 1 ? sector - 1 : Mathf.Min(sector, 3));
                if (pass == 1)
                {
                    yield return Frames(2);
                    Assert.That(strip.text, Does.Contain("1/2"));
                }
            }

            Debug.Log($"[Demo6] {power} sector {sector}, rank {run.AnomalyInventory.Level}, cards {committed}");
            if (sector == 4)
            {
                Assert.That(run.CompletedLevels, Is.EqualTo(3), "Wait for the route choice after both awards.");
                yield return CoreTestSupport.Await(() => manager.IsChoosingUpgrade);
                Assert.That(manager.DebugCurrentChoices.All(c => !(c is Subject42.Combat.OrbitalStation.OrbitalRewardData)));
                Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
                yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<LevelChoiceManager>().IsChoosing);
                Assert.That(run.CompletedLevels, Is.EqualTo(4));
                CheckSlot(power, 3);
            }
            else
            {
                yield return CheckPowerHits(player, power, sector);
                yield return NextSector();
            }
        }

        Assert.That(Object.FindFirstObjectByType<LevelChoiceManager>().DebugSelectFirstRule(), Is.True);
        yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning && run.CurrentLevel == 5 &&
            RunFlowController.Instance.Phase == RunPhase.NormalSector);
        CheckSlot(power, 3);
        RunEndService.Instance.ReturnToBunker();
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
            !SceneTransitionOverlay.IsTransitioning && Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true });
        yield return StartExpedition();
    }

    // Fix the objective type, then let the production station body, relay state
    // machine and departure callbacks resolve the actual success or cancellation.
    internal static IEnumerator PlayRelay(ProductionAnomalySite site, bool qualify, bool viaExit = false)
    {
        var active = typeof(ProductionAnomalySite).GetField("activeEvent", Hidden);
        yield return CoreTestSupport.Await(() => active.GetValue(site) is WorldEvent e && e != null);
        var spawner = Object.FindFirstObjectByType<WorldEventSpawner>();
        if (active.GetValue(site) is not OrbitalRelayEvent)
        {
            site.ClearObjectiveForDebug();
            typeof(ProductionAnomalySite).GetField("eventPrefab", Hidden).SetValue(site, spawner.EventPrefabs.OfType<OrbitalRelayEvent>().Single());
            Assert.That((bool)typeof(ProductionAnomalySite).GetMethod("SpawnEvent", Hidden).Invoke(site, null));
        }
        var relay = (OrbitalRelayEvent)active.GetValue(site);
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var station = player.Station;
        var rig = station.Rig;
        var gun = rig.Build.Items.First(w => w.IsWeapon);
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        void Move(Vector2 point)
        {
            body.position = point;
            body.transform.position = point;
            body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
        }
        var start = (CircleCollider2D)typeof(OrbitalRelayEvent).GetField("startArea", Hidden).GetValue(relay);
        Move(start.transform.TransformPoint(start.offset));
        yield return CoreTestSupport.Await(() => relay.CanInteract);
        relay.Interact();
        Assert.That(relay.IsStarted);
        if (!qualify) { relay.Cancel(); yield break; }

        float deadline = Time.realtimeSinceStartup + 24;
        while (relay != null && !relay.IsCompleted && relay.Snapshot.Phase == OrbitalRelayPhase.Stabilization &&
            Time.realtimeSinceStartup < deadline)
        {
            Assert.That(relay.ActiveNode.TryGetContactCircle(out var node, out _));
            var direction = (node - (Vector2)relay.transform.position).normalized;
            station.State.TelekineticAngle = Vector2.SignedAngle(gun.Center, direction);
            Move(node - direction * (rig.CellSpacing * gun.Center.magnitude));
            yield return null;
        }
        Assert.That(relay != null && !relay.IsCompleted && relay.Snapshot.Phase != OrbitalRelayPhase.Stabilization,
            "Earn the Relay selection through weapon contacts before departure.");
        if (viaExit)
        {
            var flow = RunFlowController.Instance;
            typeof(RunFlowController).GetProperty(nameof(RunFlowController.SectorElapsedTime)).SetValue(flow, RunStateManager.Instance.CurrentSector.Duration);
            yield return CoreTestSupport.Await(() => flow.IsExitUnlocked);
            Move(ProductionSectorExit.ActiveExits.Single().transform.position);
            yield return CoreTestSupport.Await(() => flow.IsLevelCompleted);
            Assert.That(flow.HandleExitReached(), Is.False);
        }
        else relay.Cancel();
        Assert.That(UpgradeManager.Instance.IsChoosingUpgrade, Is.True);
    }

    private static IEnumerator CheckPowerHits(CharacterSpawner player, AnomalyPowerType power, int level)
    {
        var origin = PrepareField(player);
        var actor = player.SpawnedPlayer.GetComponents<MonoBehaviour>().Single(c => c is IAnomalyPowerRuntime);
        var target = WeaponTarget();
        target.SetRuntimeMaxHealth(1000);
        var hits = new List<float>();
        var modifiers = player.SpawnedPlayer.GetComponent<PlayerCombatModifiers>();
        target.HitFeedback += (damage, _, crit) => hits.Add(damage / (crit ? 2f : 1f) / (modifiers != null ? modifiers.TotalDamageMultiplier : 1f));
        float expected;
        if (power == AnomalyPowerType.GravityOrb)
        {
            // Centre the next pulse on a damage target and put a second target outside its damage radius.
            var edge = WeaponTarget();
            edge.SetRuntimeMaxHealth(1000);
            AlignEnemy(target, origin + Vector2.right * 3);
            AlignEnemy(edge, origin + Vector2.right * 5);
            var prior = edge.transform.position;
            typeof(GravityConstruct).GetField("orbitAngle", Hidden).SetValue(actor, -145f * Time.deltaTime);
            typeof(GravityConstruct).GetField("damageTickTimer", Hidden).SetValue(actor, .42f);
            yield return Frames(9);
            Assert.That(prior.x - edge.transform.position.x, Is.GreaterThan(.3f), "Pull outside the damage core.");
            Assert.That(edge.CurrentHealth, Is.EqualTo(1000));
            Assert.That(hits.Count, Is.EqualTo(1));
            expected = 65 * AnomalyPowerLevelProfiles.GravityDamage(level);
            Object.Destroy(edge.gameObject);
        }
        else if (power == AnomalyPowerType.ArcNode)
        {
            AlignEnemy(target, origin + new Vector2(-1.45f, 4));
            yield return CoreTestSupport.Await(() => hits.Count == 2);
            expected = 40 * AnomalyPowerLevelProfiles.ArcDamage(level);
            Assert.That(hits[1], Is.EqualTo(expected).Within(.01f), "Return through the same enemy.");
        }
        else
        {
            AlignEnemy(target, origin + Vector2.right * 2.8f);
            yield return CoreTestSupport.Await(() => hits.Count > 0);
            var line = (LineRenderer)actor.GetType().GetField("coreLine", Hidden).GetValue(actor);
            Assert.That(line.startWidth, Is.EqualTo(.32f * AnomalyPowerLevelProfiles.BeamWidth(level) *
                OffensiveAttackContext.GetAttackSize(player.SpawnedPlayer)).Within(.001f));
            expected = 35 * AnomalyPowerLevelProfiles.BeamDamage(level);
        }
        Assert.That(hits[0], Is.EqualTo(expected).Within(.01f));
        Debug.Log($"[Demo6] {power} {level} base hit {hits[0]}, hits {hits.Count}");
        if (level == 1) yield return Capture("active-" + power);
        Object.Destroy(target.gameObject);
        player.Station.enabled = true;
        yield return null;
    }
}
#endif
