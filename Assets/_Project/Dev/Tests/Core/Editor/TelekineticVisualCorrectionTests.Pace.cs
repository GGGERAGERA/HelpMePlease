#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;
using Card = Subject42.Combat.OrbitalStation.OrbitalRewardKind;

// Real exit triggers, enemy spawns, pickups and cards. Only the input and the starting save are scripted.
public sealed partial class TelekineticVisualCorrectionTests
{
    [Test]
    public void DemoOpeningExperienceCurve()
    {
        var source = AssetDatabase.LoadAssetAtPath<LevelData>("Assets/_Project/Data/Stages/DefaultLevelData.asset");
        Assert.That(Enumerable.Range(1, 7).Select(source.RequiredExperience),
            Is.EqualTo(new[] { 20, 40, 80, 120, 150, 187, 234 }));
        var copy = Object.Instantiate(source);
        try
        {
            copy.openingThresholds = System.Array.Empty<int>();
            Assert.That(Enumerable.Range(1, 4).Select(copy.RequiredExperience), Is.EqualTo(new[] { 120, 150, 187, 234 }));
        }
        finally { Object.DestroyImmediate(copy); }
    }

    [UnityTest, Timeout(420000)] public IEnumerator ShortFresh() => PaceRun(false, false);
    [UnityTest, Timeout(420000)] public IEnumerator ShortBunker() => PaceRun(false, true);
    [UnityTest, Timeout(600000)] public IEnumerator LongFresh() => PaceRun(true, false);
    [UnityTest, Timeout(600000)] public IEnumerator LongBunker() => PaceRun(true, true);

    [UnityTest, Timeout(420000)] public IEnumerator StayForExpansion() => PaceRun(false, true, waitForExpansion:true);

    private static IEnumerator PaceRun(bool events, bool upgrades, int seed = 49,
        (Part kind,int x,int y)[] parts = null, AnomalyPowerType? power = null, bool waitForExpansion = false)
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        if (upgrades)
            foreach (string key in new[] { "META_HP_LEVEL", "META_XP_GAIN_LEVEL", "META_PICKUP_RADIUS_LEVEL" })
                PlayerPrefs.SetInt(key, 3);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        var previous = Time.captureDeltaTime;
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/Demo7");
        GameplayRandom.Begin(seed);
        try
        {
            var trial = new PaceTrial(events, upgrades, parts) { Power = power, WaitForExpansion = waitForExpansion };
            yield return trial.Run();
        }
        finally
        {
            Time.captureDeltaTime = previous;
            GameplayRandom.End();
        }
    }

    private sealed partial class PaceTrial
    {
        readonly bool events, upgrades;
        readonly string label;
        int sector, completed, started, xp, peak;
        float rewardPause, gridPause, lost;
        readonly Dictionary<string,int> spawns = new();
        RunStateManager run;
        TelekineticRig rig;
        PlayerHealth hp;
        RunFlowController flow;
        WorldEventSpawner world;
        Vector2 direction;
        ProductionSectorExit exit;
        float elapsed => flow.SectorElapsedTime;

        public bool WaitForExpansion;
        public PaceTrial(bool events, bool upgrades, (Part kind,int x,int y)[] parts)
        {
            this.events = events;
            this.upgrades = upgrades;
            plan = parts;
            label = plan != null ? "build-"+GameplayRandom.Seed :
                (events ? "long" : "short") + (upgrades ? "-bunker" : "-fresh");
        }

        void Log(string text) => Debug.Log($"[Pace] {label} S{sector} {text}");

        static IEnumerator Select(RouteNode node)
        {
            var button = GameObject.Find($"Route location {node.SectorNumber}-{node.Row+1}").GetComponent<Button>();
            Assert.That(button != null && button.IsInteractable(), Is.True);
            button.onClick.Invoke();
            yield return null;
            GameObject.Find("Route confirm").GetComponent<Button>().onClick.Invoke();
            yield return null;
        }

        public IEnumerator Run()
        {
            Object.FindFirstObjectByType<StartScreenController>().Begin();
            yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady:true }
                && !SceneTransitionOverlay.IsTransitioning);
            RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>(
                "Assets/_Project/Data/Characters/01_Gera.asset"));
            var meta = MetaProgressionManager.Instance;
            foreach (int value in new[] { meta.HpLevel, meta.XpGainLevel, meta.PickupRadiusLevel })
                Assert.That(value, Is.EqualTo(upgrades ? 3 : 0));
            var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
            Object.FindFirstObjectByType<BunkerPanelManager>().OpenDepthSelect(starter.transform);
            yield return null;
            var graph = (RunRouteGraph)typeof(BunkerRunStarter).GetField("surfaceGraph", Hidden).GetValue(starter);
            Log($"seed={graph.Seed} meta={meta.HpLevel}/{meta.XpGainLevel}/{meta.PickupRadiusLevel}");
            RouteNode node = null;
            for (sector=1; sector<=5; sector++)
            {
                var links = node == null ? graph.Entries : node.Next;
                int duration = plan != null || events && (sector == 2 || sector == 4) ? 90 : 30;
                node = links.Single(n => n.DurationSeconds == duration);
                float mapTime = Time.realtimeSinceStartup;
                yield return Select(node);
                if (sector == 1)
                {
                    var picker = Object.FindFirstObjectByType<ExpeditionTaskPicker>();
                    CoreTestSupport.ChooseContract(picker);
                    picker.transform.Find("TaskPanel/Launch").GetComponent<Button>().onClick.Invoke();
                }
                float selectSeconds = Time.realtimeSinceStartup - mapTime;
                yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP" &&
                    ProductionSceneComposition.Active is { IsReady:true } && !SceneTransitionOverlay.IsTransitioning &&
                    RunStateManager.Instance.CurrentLevel == sector && RunFlowController.Instance.Phase == RunPhase.NormalSector);
                run = RunStateManager.Instance;
                Assert.That(run.IsDevelopmentRun, Is.False);
                Assert.That(run.CurrentSector.RouteNode, Is.SameAs(node));
                Log($"start={run.CurrentConfig.SectorId} row={node.Row+1} {node.WorldRule?.RuleType} {node.RewardProfile} " +
                    $"timer={run.CurrentSector.Duration} map={selectSeconds:F2}s profile={run.CurrentSector.SpawnProfile.name}");
                if (Power.HasValue) CheckSite();
                yield return Fight();
                if (plan != null) { CheckExample(); yield break; }
                Assert.That(run.CompletedLevels, Is.EqualTo(sector));
            }
            Assert.That(flow.FinalBoss != null && flow.FinalBoss.IsBoss);
            if (WaitForExpansion) Assert.That(rig.Build.AvailableRadius, Is.EqualTo(4));
            else Assert.That(run.ThreatValue, events ? Is.InRange(67.5f,75f) : Is.InRange(37.5f,45f));
            Assert.That(started, events ? Is.GreaterThan(0) : Is.EqualTo(0));
            if (!events) Assert.That(run.AnomalyInventory.IsEmpty);
            else Assert.That(completed, Is.Positive);
            sector = RunRoute.FinalSector;
            Log($"boss={flow.FinalBoss.name} events={completed}/{started} threat={run.ThreatValue:F1} " +
                $"power={run.AnomalyInventory.CurrentItem?.PowerType}/{run.AnomalyInventory.Level}");
        }

        void Spawn(EnemyHealth enemy)
        {
            string key = enemy.name.Replace("(Clone)", "").Trim();
            spawns.TryGetValue(key, out int n);
            spawns[key] = n+1;
        }

        IEnumerator Fight()
        {
            var character = Object.FindFirstObjectByType<CharacterSpawner>();
            var station = character.Station;
            rig = station.Rig;
            hp = character.SpawnedPlayer.GetComponent<PlayerHealth>();
            Assert.That(hp.DebugInvulnerable, Is.False);
            var mover = hp.GetComponent<CharacterMovement2D>();
            flow = RunFlowController.Instance;
            exit = ProductionSectorExit.ActiveExits.Single();
            var map = Object.FindFirstObjectByType<LevelChoiceManager>();
            var manager = UpgradeManager.Instance;
            var experience = ExperienceManager.Instance;
            world = Object.FindFirstObjectByType<WorldEventSpawner>();
            int kills = run.GetCurrentRunKills();
            float pressure = run.ThreatValue, beforeHp = hp.CurrentHealth;
            var build = rig.Build;
            spawns.Clear();
            xp = peak = 0;
            lost = rewardPause = gridPause = 0;
            int localEvents = completed;
            objective = null;
            retreat = false;
            attempts = 0;
            world.EventStarted += e => { started++; Log($"start {e.GetType().Name} t={elapsed:F1}"); };
            world.EventCompleted += e => { completed++; Log($"paid {e.GetType().Name} t={elapsed:F1}"); };
            world.EventFailed += e => { if (e.IsStarted && hp != null && !hp.IsDead) Log($"failed {e.GetType().Name} t={elapsed:F1}"); };
            experience.DebugExperienceAdded += amount => xp += amount;
            hp.HealthChanged += (value,max) => { lost += Mathf.Max(0,beforeHp-Mathf.Max(0,value)); beforeHp=value; };
            Log($"hp={hp.CurrentHealth}/{hp.MaxHealth} xp={experience.CurrentExp}/{experience.ExpToNextLevel} " +
                $"exitDistance={Vector2.Distance(exit.transform.position, hp.transform.position):F1}");
            mover.MovementIntent = () => direction;
            EnemyHealth.SpawnConfigured += Spawn;
            float step = Time.captureDeltaTime;
            Time.captureFramerate = 25;
            projectiles = System.Array.Empty<EnemyProjectile>();
            nextScan = 0;
            float timeout = Time.realtimeSinceStartup + 115;
            float next = 15;
            bool chained = false;
            try
            {
                if (build.Reserve.Count > 0 && station.InputOwner.CanOpenConstructor)
                    Assert.That(station.InputOwner.TryToggleConstructor());
                while (!map.IsChoosing && flow.Phase != RunPhase.FinalBossCombat)
                {
                    if (ExampleReady && manager.IsRewardQueueIdle) break;
                    if (hp == null || hp.IsDead || run.IsRunEnded)
                        Assert.Fail($"{label} died S{sector} t={elapsed:F1} lost={lost:F1}, threat={run.ThreatValue:F1}");
                    if (elapsed >= next)
                    {
                        if (plan == null && !WaitForExpansion && (sector == 3 && next == 30 || sector == 4 && next == 60))
                            ScreenCapture.CaptureScreenshot($"Artifacts/GeneratedQA/Demo7/{label}-{sector}.png");
                        Log($"t={elapsed:F1} hp={hp.CurrentHealth:F0} xp={xp} kills={run.GetCurrentRunKills()-kills} enemies={EnemyHealth.ActiveInstances.Count} pos={hp.transform.position} exit={exit.transform.position}");
                        next += 15;
                    }
                    if (Time.realtimeSinceStartup > timeout) Assert.Fail($"stuck {label} sector {sector}");
                    peak = Mathf.Max(peak, EnemyHealth.ActiveInstances.Count);
                    if (!chained && rig.ChainJumps > 0)
                    {
                        chained = true;
                        Log($"chain damage t={elapsed:F1}");
                    }
                    if (rig.Editing)
                    {
                        float start = Time.realtimeSinceStartup;
                        if (plan == null) InstallReserve();
                        else if (!PiecesReady) MountExample();
                        Assert.That(station.InputOwner.TryToggleConstructor());
                        yield return null;
                        gridPause += Time.realtimeSinceStartup-start;
                    }
                    else if (manager.IsChoosingUpgrade && manager.DebugCurrentChoices?.Count > 0 &&
                             station.RewardFlow.IsAwaitingConstructor == false && station.RewardFlow.PendingReward == null)
                    {
                        float start = Time.realtimeSinceStartup;
                        var cards = manager.DebugCurrentChoices;
                        int index = cards[0] is OrbitalRewardData ? Choose(cards.Cast<OrbitalRewardData>().ToArray()) : 0;
                        var button = Object.FindFirstObjectByType<UpgradePanelView>().CardViews[index].GetComponent<Button>();
                        yield return CoreTestSupport.Await(button.IsInteractable);
                        button.onClick.Invoke();
                        yield return null;
                        rewardPause += Time.realtimeSinceStartup-start;
                    }
                    else
                    {
                        if (Time.timeScale > 0)
                        {
                            Vector2 pos = hp.transform.position;
                            station.TestRigTurn = Aim(pos);
                            direction = flow.Phase == RunPhase.NormalSector ? Move(pos) : Dodge(pos);
                        }
                        else direction = Vector2.zero;
                        yield return null;
                    }
                }
                if (sector == 1 && plan == null)
                {
                    Assert.That(build.Items.Count(i => i.IsWeapon), Is.GreaterThanOrEqualTo(2));
                    Assert.That(build.Items.Any(i => i.IsModule && rig.LinkedWeapons(i) > 0), Is.True);
                }
                Log($"end t={elapsed:F1} threat={pressure:F1}->{run.ThreatValue:F1} xp={xp} lv={experience.CurrentLevel} " +
                    $"kills={run.GetCurrentRunKills()-kills} shots={rig.ShotsFired} peak={peak} loss={lost:F1} hp={hp.CurrentHealth:F1} " +
                    $"pauses={rewardPause:F2}/{gridPause:F2} events={completed-localEvents} size={build.AvailableRadius*2+1} " +
                    $"grid={string.Join(",",build.Items.Select(w=>w.Kind.ToString()+w.Level))} reserve={build.Reserve.Count} " +
                    $"spawns={string.Join(",",spawns.Select(pair=>pair.Key+":"+pair.Value))}");
            }
            finally
            {
                EnemyHealth.SpawnConfigured -= Spawn;
                if (station != null) station.TestRigTurn = null;
                if (mover != null) mover.MovementIntent = null;
                Time.captureDeltaTime = step;
            }
        }

        int Choose(OrbitalRewardData[] hand)
        {
            if (plan != null && !PiecesReady) return PickExample(hand);
            var owned = rig.Build.Items.Concat(rig.Build.Reserve).ToArray();
            int score(OrbitalRewardData card)
            {
                if (card.RewardKind == Card.RigExpansion) return 100;
                if (events && hp.CurrentHealth <= 70 && card.RewardKind == Card.MaxHealth) return 90;
                if (OrbitalRewardProvider.GetRigPart(card.RewardKind) is not Part part) return 0;
                if (TelekineticRig.WeaponKind(part)) return owned.Count(w => w.IsWeapon) < 2 ? 80 : 40;
                if (!owned.Any(i => i.IsModule)) return 70;
                return part is Part.DMG or Part.Chain or Part.Splash or Part.FR ? 55 : 25;
            }
            int pick = Enumerable.Range(0,hand.Length).OrderByDescending(i=>score(hand[i])).First();
            Log($"offer t={elapsed:F1} [{string.Join(",",hand.Select(c=>c.RewardKind))}] pick={hand[pick].RewardKind}");
            return pick;
        }

        void InstallReserve()
        {
            var build = rig.Build;
            int radius = build.AvailableRadius;
            foreach (var item in build.Reserve.ToArray())
            {
                int best = int.MinValue, turn = 0;
                Vector2Int place = default;
                for (int y=-radius;y<=radius;y++)
                for (int x=-radius;x<=radius;x++)
                for (int r=0;r<(item.CellCount==1 ? 1 : 4);r++)
                {
                    var p = new Vector2Int(x,y);
                    if (!build.CanPlace(item.Kind,p,r)) continue;
                    int score = -p.sqrMagnitude;
                    foreach (var other in build.Items)
                    {
                        if (item.IsWeapon == other.IsWeapon) continue;
                        if (!TelekineticRig.Affects(item.IsWeapon ? other.Kind : item.Kind, item.IsWeapon ? item : other)) continue;
                        if (item.Footprint.Any(offset => TelekineticBuild.Sides.Any(s =>
                            other.Contains(p+TelekineticItem.RotateOffset(offset,r)+s)))) score+=50;
                    }
                    if (score > best) { best=score; place=p; turn=r; }
                }
                if (best != int.MinValue) Assert.That(rig.Place(item.Kind,place,turn));
            }
        }

        // Send the same left/right intent as Q/E. The runtime still owns energy, angular speed and shots.
        int Aim(Vector2 pos)
        {
            float best = float.MaxValue, error = 0;
            foreach (var enemy in EnemyHealth.ActiveInstances)
            {
                if (enemy == null || enemy.IsDead) continue;
                var delta = (Vector2)enemy.transform.position-pos;
                float distance = delta.magnitude;
                if (distance > 16f) continue;
                foreach (var weapon in rig.Build.Items)
                {
                    if (!weapon.IsWeapon || weapon.Kind == Part.Saw) continue;
                    float angle = Mathf.DeltaAngle(weapon.Heading+rig.Angle,Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg);
                    float cost = Mathf.Abs(angle)*.065f + distance + Mathf.Max(0,distance-rig.Settings(weapon).Range);
                    if (cost < best) { best=cost; error=angle; }
                }
            }
            return Mathf.Abs(error) <= 2.4f ? 0 : error > 0 ? 1 : -1;
        }

        float nextScan;
        EnemyProjectile[] projectiles;
        Vector2 Dodge(Vector2 pos)
        {
            Vector2 push = Vector2.zero;
            if (Time.time >= nextScan)
            {
                nextScan = Time.time+.16f;
                projectiles = Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None);
            }
            foreach (var projectile in projectiles)
            {
                if (projectile == null || !projectile.isActiveAndEnabled) continue;
                Vector2 v = projectile.DebugTravelVelocity;
                Vector2 toPlayer = pos-(Vector2)projectile.transform.position;
                float until = Vector2.Dot(toPlayer,v)/Mathf.Max(.01f,v.sqrMagnitude);
                if (until <= 0 || until > .46f) continue;
                Vector2 side = toPlayer-v*until;
                if (side.sqrMagnitude < 1.6f) push += side.normalized*2.6f;
            }
            foreach(var e in EnemyHealth.ActiveInstances)
            {
                if(e == null || e.IsDead) continue;
                Vector2 away = pos-(Vector2)e.transform.position;
                push += away.normalized * Mathf.Max(0,4f-away.magnitude);
            }
            if (!GameplayAreaService.Instance.IsInsidePlayableArea(pos,4f)) push -= pos.normalized*2;
            return Vector2.ClampMagnitude(push,2.4f);
        }

        // Use the entry sector for the starting build. Prefer Relay, then a marked corridor.
        WorldEvent objective;
        int attempts;
        Vector2? Objective(Vector2 pos)
        {
            if (Power.HasValue) objective = SiteEvent;
            else if (world.ActiveEvent == null && (attempts >= 2 || elapsed < 16 || flow.ExitMinimumTimeRemaining < 28)) return null;
            else if (objective == null || objective.IsCompleted)
                objective = world.SpawnedEvents.Where(e=>e != null && !e.IsCompleted &&
                        (e is OrbitalRelayEvent || e is CorridorEvent))
                    .OrderBy(e=>e is OrbitalRelayEvent ? 0 : 1)
                    .ThenBy(e=>((Vector2)e.transform.position-pos).sqrMagnitude).FirstOrDefault();
            var target = objective;
            if (target == null) return null;
            if (target.CanInteract) { target.Interact(); attempts++; }
            if (target == null) return null;
            if (!target.IsStarted)
            {
                Vector2 origin = target.transform.position;
                if (target.TryGetComponent<CircleCollider2D>(out var area))
                    origin = area.transform.TransformPoint(area.offset);
                return Vector2.ClampMagnitude(origin-pos,1);
            }
            if (target is OrbitalRelayEvent relay)
            {
                if (relay.Snapshot.Stabilized) return null;
                return OrbitalRelayBotSteering.GetDesiredMovement(relay,hp.GetComponentInChildren<OrbitalStationRuntime>(),pos);
            }
            if (target is ICorridorNavigation corridor)
                return CorridorBotSteering.Desired(corridor.GetNavigationSnapshot(),pos);
            return null;
        }

        bool retreat;
        Vector2 Move(Vector2 pos)
        {
            // A second detour in the late wave costs more HP. Keep an escape margin.
            int margin = completed == 0 ? 40 : sector == 2 ? 70 : 100;
            bool pursue = Power.HasValue ? PiecesReady && !special.IsCompleted :
                events && (sector == 2 || sector == 4) && (world.ActiveEvent != null || hp.CurrentHealth > margin);
            if (pursue && Objective(pos) is Vector2 follow)
            {
                if (!events || objective == null || objective.IsStarted) return follow;
                // While approaching the marker, steer around a crowd instead of walking through it.
                Vector2 avoid = Dodge(pos);
                if (Vector2.Dot(avoid,follow) < -1f)
                    follow = Vector2.Perpendicular(avoid).normalized;
                return Vector2.ClampMagnitude(follow + avoid*.45f,1);
            }
            Vector2 toExit = (Vector2)exit.transform.position-pos;
            bool depart = plan == null && !(WaitForExpansion && sector == 5 && rig.Build.AvailableRadius < 4);
            if (depart && exit.IsAvailable)
            {
                if (toExit.magnitude < .6f) retreat = true;
                if (toExit.magnitude > 4f) retreat = false;
                if (retreat) return -pos.normalized;
                return Vector2.ClampMagnitude(toExit,1);
            }
            // Stage outside the trigger. Walking in before activation does not count as an exit.
            if (depart && flow.ExitMinimumTimeRemaining < toExit.magnitude/4f+1.5f)
                return Vector2.ClampMagnitude(toExit.normalized * Mathf.Clamp(toExit.magnitude-4.2f,-1,1) + Dodge(pos)*.6f,1);
            float nearest=16*16;
            Vector2 target = new Vector2(Mathf.Cos(elapsed*.6f),Mathf.Sin(elapsed*.6f))*.25f;
            foreach (var gem in ExperiencePickup.DebugActive)
            {
                if (gem == null) continue;
                var delta = (Vector2)gem.transform.position-pos;
                float cost = gem is RarePickup && hp.CurrentHealth < hp.MaxHealth ? delta.sqrMagnitude*.18f : delta.sqrMagnitude;
                if (cost < nearest) { nearest=cost; target=delta.normalized*1.6f; }
            }
            return Vector2.ClampMagnitude(target + Dodge(pos),1);
        }
    }
}
#endif
