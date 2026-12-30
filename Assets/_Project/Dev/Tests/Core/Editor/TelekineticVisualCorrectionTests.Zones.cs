#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;

public sealed partial class TelekineticVisualCorrectionTests
{
    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator CarrierFieldsInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckCarrierFields);
    }

    private static IEnumerator CheckCarrierFields(CharacterSpawner player)
    {
        WorldRuleController.Instance?.Clear();
        var world = LevelAnomalyController.Instance;
        var origin = PrepareField(player);
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        float walking = movement.WalkingSpeed;
        var station = player.Station;
        var rig = station.Rig;
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, -1, 0, 0));
        var right = rig.Build.At(Vector2Int.right);
        var left = rig.Build.At(Vector2Int.left);
        var definitions = ProductionExplorationSectorController.ActiveInstance.Config.NormalAnomalies;
        void TryAssign(EnemyHealth enemy, int sector) =>
            typeof(LevelAnomalyController).GetMethod("TryAssignCarrier", Hidden)
                .Invoke(world, new object[] { enemy.gameObject, sector, definitions });
        float Speed(EnemyHealth enemy) => (float)typeof(AnomalyCarrier).GetMethod("EnemySpeed",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { enemy.transform });
        void Move(EnemyHealth enemy, Vector2 position)
        {
            enemy.transform.position = position;
            enemy.GetComponent<Rigidbody2D>().position = position;
            Physics2D.SyncTransforms();
        }
        var follower = WeaponTarget();
        Move(follower, origin + new Vector2(2, 1.4f));
        for (int sector = 2; sector <= 4; sector++)
        {
            world.BeginSiteLayout();
            ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
            var host = WeaponTarget();
            host.SetRuntimeMaxHealth(500);
            // Keep the next field's warmup running: a nearby XP drop would pause for a card.
            typeof(EnemyHealth).GetField("lootPrefab", Hidden).SetValue(host, null);
            var center = origin + Vector2.right * AnomalyCarrier.Radius;
            Move(host, center);
            TryAssign(host, 1);
            TryAssign(host, 5);
            Assert.That(world.Carrier, Is.Null);
            TryAssign(host, sector);
            var field = world.Carrier;
            Assert.That(field, Is.Not.Null);
            Assert.That(field.Active, Is.False);
            TryAssign(follower, sector);
            Assert.That(world.Carrier, Is.SameAs(field));
            yield return CoreTestSupport.Await(() => field.Active);
            Assert.That(Speed(host), Is.EqualTo(1f));
            left.ShotRemaining = right.ShotRemaining = 1;
            rig.Tick(.01f, false, false, true);
            yield return Frames(4);
            var shot = $"{Output}/carrier-{field.Kind}-{System.Guid.NewGuid():N}.png";
            ScreenCapture.CaptureScreenshot(shot);
            yield return CoreTestSupport.Await(() => System.IO.File.Exists(shot) && new System.IO.FileInfo(shot).Length > 1000);
            Debug.Log("[Carrier42] " + shot);
            if (sector == 2)
            {
                Move(host, origin + Vector2.right * 1.5f);
                Assert.That(Speed(follower), Is.EqualTo(.65f).Within(.001f));
                float expectedWalk = Mathf.Lerp(1, .65f, RunStateManager.Instance.AnomalyModifiers.StasisPlayerEffectMultiplier);
                Assert.That(movement.WalkingSpeed / walking, Is.EqualTo(expectedWalk).Within(.001f));
                float Travel(float distance) => (float)typeof(LevelAnomalyController).GetMethod("ProjectileTravel", Hidden)
                    .Invoke(world, new object[] { field.Center - Vector2.right * (AnomalyCarrier.Radius + 1), Vector2.right, distance });
                Assert.That(Travel(2), Is.EqualTo(1.45f).Within(.001f));
                Assert.That(Travel(2 + 2 * AnomalyCarrier.Radius / .45f), Is.EqualTo(2 + 2 * AnomalyCarrier.Radius).Within(.001f));
                var fixedZone = Field(LocalAnomalyType.Stasis, origin, 5);
                yield return Frames(5);
                Assert.That(movement.WalkingSpeed / walking, Is.EqualTo(expectedWalk).Within(.001f));
                Assert.That(Speed(follower), Is.EqualTo(1f), "Fixed field owns the speed at a seam.");
                world.CollapseSiteZone(fixedZone);
                Move(host, origin + Vector2.right * 6);
                yield return Frames(5);
                Assert.That(movement.WalkingSpeed, Is.EqualTo(walking).Within(.001f));
                Assert.That(Speed(follower), Is.EqualTo(1f));
            }
            else if (sector == 3)
            {
                Assert.That(Speed(follower), Is.EqualTo(1.5f).Within(.001f));
                Assert.That(rig.RateFactor(right), Is.EqualTo(1.5f));
                Assert.That(rig.RateFactor(left), Is.EqualTo(1f));
                int shots = right.Shots;
                rig.Tick(.7f, false, false, true);
                Assert.That(right.Shots, Is.EqualTo(shots + 1));
                var fixedZone = Field(LocalAnomalyType.Berserk, center, 5);
                rig.Tick(.01f, false, false, true);
                Assert.That(rig.RateFactor(right), Is.EqualTo(1.5f), "No double bonus.");
                world.CollapseSiteZone(fixedZone);
                Move(host, origin - Vector2.right * AnomalyCarrier.Radius);
                rig.Tick(.01f, false, false, true);
                Assert.That(rig.RateFactor(right), Is.EqualTo(1f));
                Assert.That(rig.RateFactor(left), Is.EqualTo(1.5f));
            }
            else
            {
                int ahead = right.Shots, behind = left.Shots;
                left.ShotRemaining = right.ShotRemaining = 0;
                rig.Tick(.01f, false, false, true);
                Assert.That(right.Shots, Is.EqualTo(ahead));
                Assert.That(left.Shots, Is.EqualTo(behind + 1));
                var turretPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/_Project/prefabs/Enemies/p_EnemyTurret2.prefab");
                var turret = Object.Instantiate(turretPrefab, center + Vector2.up, Quaternion.identity);
                var line = turret.GetComponent<LineRenderer>();
                var shooter = WeaponTarget("p_Enemy_Shooter");
                Move(shooter, center + Vector2.down);
                var gun = shooter.GetComponent<EnemyShooterMovement>();
                bool Shoot() => (bool)typeof(EnemyShooterMovement).GetMethod("ShootInDirection", Hidden)
                    .Invoke(gun, new object[] { Vector2.down });
                Assert.That(Shoot(), Is.False);
                EnemyDebugAiFreeze.SetFrozen(false);
                yield return Frames(3);
                Assert.That(line.enabled, Is.False, "Suppressed turret must cancel aim.");
                Move(host, origin + Vector2.right * 7);
                yield return Frames(3);
                Assert.That(line.enabled, Is.True, "Turret must telegraph again before firing.");
                var prior = Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None);
                Assert.That(Shoot(), Is.True);
                var inFlight = Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None).Except(prior).Single();
                rig.Tick(.01f, false, false, true);
                Assert.That(right.Shots, Is.EqualTo(ahead + 1), "Only one shot after release.");
                Move(host, center);
                var launch = inFlight.transform.position;
                Assert.That(AnomalyCarrier.BlocksShot(launch), Is.True);
                yield return Frames(3);
                Assert.That(inFlight.transform.position.y, Is.LessThan(launch.y), "The jammer must not stop bullets in flight.");
                Object.Destroy(turret);
                Object.Destroy(shooter.gameObject);
                EnemyDebugAiFreeze.SetFrozen(true);
            }
            Debug.Log($"[Carrier42] {field.Kind} contact, movement and overlap OK");
            Move(host, center);
            host.TakeDamage(100000, center);
            Assert.That(field.Active, Is.False);
            Assert.That(AnomalyCarrier.BlocksShot(center), Is.False);
            Assert.That(Speed(follower), Is.EqualTo(1f));
            TryAssign(follower, sector);
            Assert.That(follower.GetComponent<AnomalyCarrier>(), Is.Null, "No respawn after death.");
            yield return null;
        }
    }

    [Category("Core"), UnityTest, Timeout(90000)]
    public IEnumerator DirectedWeatherLayersInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckDirectedWeatherLayers);
    }

    private static IEnumerator CheckDirectedWeatherLayers(CharacterSpawner player)
    {
        Vector2 origin = PrepareField(player);
        var station = player.Station;
        var rig = station.Rig;
        var combat = (ProductionOrbitalCombatAdapter)station.Combat;
        var weather = WorldRuleController.Instance;
        var windRule = AssetDatabase.LoadAssetAtPath<WorldRuleData>("Assets/_Project/Data/World/Rules/WorldRule_Wind.asset");
        Assert.That(windRule, Is.Not.Null);
        weather.Apply(windRule);
        Vector2 wind = weather.ProjectileWindVelocity;
        Assert.That(wind.sqrMagnitude, Is.GreaterThan(.01f));
        Vector2 heading = Vector2.Perpendicular(wind).normalized;
        rig.TickDirected(0, origin + heading * 10, true);
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, Vector2.SignedAngle(Vector2.right, heading))), Is.LessThan(.01f));
        combat.DebugClearProjectiles();
        const float dt = .04f;
        Vector2 nominal = heading * rig.Pistol.ProjectileSpeed;
        var projectiles = (IList)combat.GetType().GetField("projectiles", Hidden).GetValue(combat);
        void Shoot() => combat.SpawnRigDirectionalProjectile(origin, heading, rig.Pistol, null, 8, 1, 0);
        void Check(Vector2 expected, float traveled)
        {
            var shot = projectiles.Cast<object>().Single(s => (bool)s.GetType().GetField("Active").GetValue(s));
            var pos = (Vector2)shot.GetType().GetField("Position").GetValue(shot);
            Assert.That((pos - origin - expected).magnitude, Is.LessThan(.002f), "Weather and local field determine actual travel.");
            Assert.That((float)shot.GetType().GetField("RemainingRange").GetValue(shot),
                Is.EqualTo(rig.Pistol.Range - traveled).Within(.002f));
            var aim = (Vector2)shot.GetType().GetField("Direction").GetValue(shot);
            Assert.That(Vector2.Dot(aim, heading), Is.GreaterThan(.999f), "Weather should not accumulate changes to fired heading.");
        }

        Shoot();
        Vector2 drift = (nominal + wind) * dt;
        combat.Tick(dt);
        Check(drift, drift.magnitude);
        weather.Clear();
        combat.Tick(dt);
        Check(drift + nominal * dt, drift.magnitude + nominal.magnitude * dt);

        combat.DebugClearProjectiles();
        weather.Apply(windRule);
        var stasis = (StasisZone)Field(LocalAnomalyType.Stasis, origin, 5);
        rig.TickDirected(0, origin + heading * 10, true);
        Assert.That(rig.ActiveAnomaly, Is.EqualTo(LocalAnomalyType.Stasis));
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, Vector2.SignedAngle(Vector2.right, heading))), Is.LessThan(.01f),
            "Stasis cannot slow the directed aim angle.");
        combat.DebugClearProjectiles();
        Shoot();
        float stasisScale = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset").ProjectileSpeedMultiplier;
        Vector2 combined = (nominal + weather.ProjectileWindVelocity) * dt * stasisScale;
        combat.Tick(dt);
        Check(combined, combined.magnitude);
        combat.DebugClearProjectiles();
        LevelAnomalyController.Instance.CollapseSiteZone(stasis);
        weather.Clear();
        yield return null;
    }

    [Category("Core"), UnityTest, Timeout(90000)]
    public IEnumerator DirectedInterferenceInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckDirectedInterference);
    }

    private static IEnumerator CheckDirectedInterference(CharacterSpawner player)
    {
        Vector2 origin = PrepareField(player);
        WorldRuleController.Instance?.Clear();
        var station = player.Station;
        var rig = station.Rig;
        var combat = (ProductionOrbitalCombatAdapter)station.Combat;
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, -1, 0, 0));
        var right = rig.Build.At(Vector2Int.right);
        var left = rig.Build.At(Vector2Int.left);
        rig.TickDirected(0, origin + Vector2.right * 10, true);
        var views = (System.Collections.Generic.Dictionary<int, GameObject>)
            typeof(TelekineticRig).GetField("views", Hidden).GetValue(rig);
        var field = Field(LocalAnomalyType.Gravity, views[right.Id].transform.position, 1.4f, 2);
        Assert.That(field.FocusArea.OverlapPoint(views[right.Id].transform.position), Is.True);
        Assert.That(field.FocusArea.OverlapPoint(views[left.Id].transform.position), Is.False);
        Assert.That(field.FocusArea.OverlapPoint(origin), Is.False);
        // Wait inside the useful part of a predictable combat-clock pulse, without firing.
        for (int i = 0; i < 10 && Mathf.Abs(Mathf.Sin(rig.CombatSeconds * 2.1f)) < .55f; i++)
            rig.TickDirected(.2f, origin + Vector2.right * 10, true);

        var shots = new System.Collections.Generic.Dictionary<int, (long id, Vector2 direction)>();
        void Fired(long id, int weapon, Vector2 direction) => shots[weapon] = (id, direction);
        var projectiles = (IList)combat.GetType().GetField("projectiles", Hidden).GetValue(combat);
        void FireAndCheck(Vector2 heading, TelekineticItem affected, TelekineticItem unaffected)
        {
            combat.DebugClearProjectiles();
            shots.Clear();
            right.ShotRemaining = left.ShotRemaining = 0;
            rig.TickDirected(0, origin + heading * 10, true);
            Assert.That(shots.Count, Is.EqualTo(2));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, Vector2.SignedAngle(Vector2.right, heading))), Is.LessThan(.01f));
            Assert.That(Mathf.Abs(Vector2.SignedAngle(heading, shots[affected.Id].direction)), Is.GreaterThan(5f));
            Assert.That(Mathf.Abs(Vector2.SignedAngle(heading, shots[unaffected.Id].direction)), Is.LessThan(.01f));
            foreach (var item in new[] { affected, unaffected })
            {
                var view = views[item.Id].transform;
                Assert.That(Vector2.Dot((Vector2)view.right, heading), Is.GreaterThan(.999f), "Interference does not rotate the barrel.");
                var shot = projectiles.Cast<object>().Single(s => (bool)s.GetType().GetField("Active").GetValue(s)
                    && (long)s.GetType().GetField("Sequence").GetValue(s) == shots[item.Id].id);
                var pos = (Vector2)shot.GetType().GetField("Position").GetValue(shot);
                Assert.That((pos - (Vector2)view.position - heading * .3f).magnitude, Is.LessThan(.002f),
                    "Projectile still starts at the real muzzle.");
            }
        }
        combat.ProjectileSpawned += Fired;
        try
        {
            FireAndCheck(Vector2.right, right, left);
            FireAndCheck(Vector2.left, left, right);
        }
        finally { combat.ProjectileSpawned -= Fired; }
        combat.DebugClearProjectiles();
        LevelAnomalyController.Instance.CollapseSiteZone(field);
        field = Field(LocalAnomalyType.Gravity, origin, 4);
        right.ShotRemaining = left.ShotRemaining = 60;
        rig.TickDirected(.3f, origin + Vector2.up * 10, true);
        Assert.That(rig.ActiveAnomaly, Is.EqualTo(LocalAnomalyType.Gravity));
        station.enabled = true;
        Assert.That(rig.DistortCenter(Vector2.right), Is.EqualTo(Vector2.right), "RMB displacement stays under direct player control.");
        station.enabled = false;
        LevelAnomalyController.Instance.CollapseSiteZone(field);
        yield return null;
    }

    private static LocalAnomalyZone Field(LocalAnomalyType type, Vector2 center, float width, float height = 5)
    {
        var data = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>($"Assets/_Project/Data/Anomalies/LocalAnomaly_{type}.asset");
        var field = LevelAnomalyController.Instance.SpawnSiteZone(data, center, new Vector2(width, height));
        Assert.That(field, Is.Not.Null);
        Physics2D.SyncTransforms();
        return field;
    }

    private static Vector2 PrepareField(CharacterSpawner player)
    {
        var station = player.Station;
        station.enabled = false;
        ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        var area = GameplayAreaService.Instance.PlayableArea.bounds;
        var zones = Object.FindObjectsByType<LocalAnomalyZone>(FindObjectsSortMode.None);
        for (int y = 4; y < 16; y++)
        for (int x = 4; x < 16; x++)
        {
            Vector2 start = new(Mathf.Lerp(area.min.x, area.max.x, x / 20f), Mathf.Lerp(area.min.y, area.max.y, y / 20f));
            var bounds = new Bounds(start + Vector2.right * 2, new Vector3(12, 8, 10));
            if (zones.Any(z => z.FocusArea != null && z.FocusArea.bounds.Intersects(bounds))) continue;
            if (Physics2D.OverlapBoxAll(start, new Vector2(3, 3), 0).Any(c => !c.isTrigger && c.attachedRigidbody != body)) continue;
            body.position = start;
            body.transform.position = start;
            body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            station.GetComponent<OrbitalCenterShift>().Refresh();
            return start;
        }
        Assert.Fail("No clear area to compare field boundaries.");
        return default;
    }

    [Category("Core"), UnityTest, Timeout(90000)]
    public IEnumerator StasisInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckStasis);
    }

    private static IEnumerator CheckStasis(CharacterSpawner player)
    {
        WorldRuleController.Instance?.Clear(); // Isolate the local effect from global wind.
        var origin = PrepareField(player);
        var station = player.Station;
        var rig = station.Rig;
        var world = LevelAnomalyController.Instance;
        var combat = (ProductionOrbitalCombatAdapter)station.Combat;
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, -1, 0, 0));
        float walking = movement.WalkingSpeed;
        var field = Field(LocalAnomalyType.Stasis, origin + Vector2.right * 2, 2);
        yield return Frames(8);
        var center = station.GetComponent<OrbitalCenterShift>();
        yield return WaitForPointer(center);
        Steer(center, Vector2.right * 1.5f, 1);
        rig.AutoRotate = true;
        rig.Tick(.5f, false, false, true);
        Assert.That(rig.ActiveAnomaly, Is.Null, "Only the station entered Stasis.");
        Assert.That(rig.Angle, Is.EqualTo(6).Within(.001));
        rig.AutoRotate = false;
        Steer(center, Vector2.zero, 1, false);
        Assert.That(movement.WalkingSpeed, Is.EqualTo(walking).Within(.001));

        var shots = (IList)combat.GetType().GetField("projectiles", Hidden).GetValue(combat);
        void Shoot()
        {
            combat.SpawnRigDirectionalProjectile(origin, Vector2.right, rig.Pistol, null, 8, 1, 0);
        }
        void CheckPosition(float distance)
        {
            var shot = shots.Cast<object>().Single(s => (bool)s.GetType().GetField("Active").GetValue(s));
            var position = (Vector2)shot.GetType().GetField("Position").GetValue(shot);
            Assert.That(position.x - origin.x, Is.EqualTo(distance).Within(.001), "World distance");
            Assert.That((float)shot.GetType().GetField("RemainingRange").GetValue(shot),
                Is.EqualTo(rig.Pistol.Range - distance).Within(.001), "Range spent only on distance travelled");
        }
        Shoot();
        float speed = rig.Pistol.ProjectileSpeed;
        combat.Tick(2 / speed);
        CheckPosition(1.45f);
        combat.Tick((2 / .45f) / speed);
        CheckPosition(4);
        combat.Tick((rig.Pistol.Range - 4.01f) / speed);
        Assert.That(combat.LabActiveProjectileCount, Is.EqualTo(1));
        combat.Tick(.02f / speed);
        Assert.That(combat.LabActiveProjectileCount, Is.Zero);
        Shoot();
        combat.Tick((2 + 2 / .45f) / speed);
        CheckPosition(4);
        combat.DebugClearProjectiles();

        var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/projectiles/Enemy/p_Enemy_Bullet.prefab");
        var bullet = Object.Instantiate(source, origin + new Vector2(1.5f, 1.5f), Quaternion.identity).GetComponent<EnemyProjectile>();
        bullet.Initialize(Vector2.right);
        foreach (float x in new[] { 1.5f, 3.5f })
        {
            bullet.transform.position = origin + new Vector2(x, 1.5f);
            Physics2D.SyncTransforms();
            yield return Frames(3);
            Vector2 previous = bullet.transform.position;
            yield return null;
            var wind = WorldRuleController.Instance != null ? WorldRuleController.Instance.ProjectileWindVelocity : Vector2.zero;
            var expected = (Vector2.right * 4 + wind) * (x < 3 ? .45f : 1);
            var actual = ((Vector2)bullet.transform.position - previous) / Time.deltaTime;
            Assert.That((actual - expected).magnitude, Is.LessThan(.01f), "Enemy shot speed, including trigger contacts.");
            Assert.That((bullet.DebugTravelVelocity - expected).magnitude, Is.LessThan(.01f));
        }
        Object.Destroy(bullet.gameObject);
        world.CollapseSiteZone(field);
        field = Field(LocalAnomalyType.Stasis, origin, 3);
        yield return Frames(10);
        Assert.That(movement.WalkingSpeed / walking, Is.EqualTo(Mathf.Lerp(1, .65f,
            RunStateManager.Instance.AnomalyModifiers.StasisPlayerEffectMultiplier)).Within(.001));
        rig.AutoRotate = true;
        float angle = rig.Angle;
        rig.Tick(1, false, false, true);
        rig.Tick(1, true, false, true);
        Assert.That(Mathf.DeltaAngle(angle, rig.Angle), Is.EqualTo(6 + 45).Within(.001));
        Assert.That(rig.RotationEnergy, Is.EqualTo(75).Within(.001));
        world.CollapseSiteZone(field);
        rig.Tick(.5f, true, false, true);
        Assert.That(Mathf.DeltaAngle(angle, rig.Angle), Is.EqualTo(96).Within(.001));
        Assert.That(movement.WalkingSpeed, Is.EqualTo(walking).Within(.001));
        yield return ShowSite(player, LocalAnomalyType.Stasis);
        station.enabled = true;
    }

    // Inspect the generated site with its normal territory fill and boundary, in addition to
    // the narrow controlled fields used for deterministic measurements.
    private static IEnumerator ShowSite(CharacterSpawner player, LocalAnomalyType type)
    {
        var areaCenter = GameplayAreaService.Instance.PlayableArea.bounds.center;
        var site = ProductionAnomalySite.ActiveSites.FirstOrDefault(s =>
        {
            if (s.IsSpecial || s.AnomalyZone == null || s.AnomalyZone.AnomalyType != type) return false;
            var rect = s.TerritoryBounds;
            float outside = rect.center.x > areaCenter.x ? rect.xMin - 2.5f : rect.xMax + 2.5f;
            return LevelAnomalyController.Instance.FindOrbitZone(new Vector2(outside, rect.center.y))?.AnomalyType != type;
        });
        if (site == null)
        {
            Debug.Log($"[Demo5] This route has no {type} site.");
            yield break;
        }
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        var station = player.Station;
        var center = station.GetComponent<OrbitalCenterShift>();
        var movement = body.GetComponent<CharacterMovement2D>();
        var filter = movement.DirectionalInputFilter;
        movement.DirectionalInputFilter = null;
        var bounds = site.TerritoryBounds;
        float side = bounds.center.x > GameplayAreaService.Instance.PlayableArea.bounds.center.x ? 1 : -1;
        Vector2 start = new((side > 0 ? bounds.xMin : bounds.xMax) - side * 2.5f, bounds.center.y);
        body.position = start;
        body.transform.position = start;
        Physics2D.SyncTransforms();
        center.Refresh();
        var rig = station.Rig;
        rig.AutoRotate = false;
        station.State.TelekineticAngle = side > 0 ? 0 : 180;
        yield return Frames(45);
        yield return WaitForPointer(center);
        Steer(center, Vector2.right * (side * 2.5f), 1);
        rig.Tick(0, false, false, true);
        var gun = rig.Build.At(Vector2Int.right);
        var opposite = rig.Build.At(Vector2Int.left);
        Assert.That(rig.ActiveAnomaly, Is.Not.EqualTo(type));
        if (type == LocalAnomalyType.Berserk)
        {
            Assert.That(rig.RateFactor(gun), Is.EqualTo(1.5f));
            Assert.That(rig.RateFactor(opposite), Is.EqualTo(1));
        }
        else if (type == LocalAnomalyType.Glitch)
        {
            rig.Tick(7.25f, false, false, true);
            Assert.That(rig.GlitchWarning, Is.True);
            yield return Capture("glitch-warning");
            LocalizationService.Instance.SetLanguage(GameLanguage.English);
            rig.Tick(1, false, false, true);
            Assert.That(rig.GlitchWarning, Is.False);
            Assert.That(rig.RateFactor(gun), Is.Not.EqualTo(1.5f));
        }
        else
        {
            var combat = (ProductionOrbitalCombatAdapter)station.Combat;
            combat.SpawnRigDirectionalProjectile(start, Vector2.right * side, rig.Pistol, null, 8, 1, 0);
            combat.Tick(6 / rig.Pistol.ProjectileSpeed);
        }
        Debug.Log($"[Demo5] Captured generated {type} site");
        yield return Capture("site-" + type);
        movement.DirectionalInputFilter = filter;
    }

    [Category("Core"), UnityTest, Timeout(90000)]
    public IEnumerator BerserkInMvp()
    {
        OpenStartScreen();
        // The two-cell sniper in this scenario extends beyond the starting grid.
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckBerserk);
    }

    private static IEnumerator CheckBerserk(CharacterSpawner player)
    {
        var origin = PrepareField(player);
        var station = player.Station;
        var rig = station.Rig;
        var center = station.GetComponent<OrbitalCenterShift>();
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, -1, 0, 0));
        var world = LevelAnomalyController.Instance;
        var field = Field(LocalAnomalyType.Berserk, origin + Vector2.right * 6, 2);
        yield return Frames(6);
        var right = rig.Build.At(Vector2Int.right);
        var left = rig.Build.At(Vector2Int.left);
        yield return WaitForPointer(center);
        Steer(center, Vector2.right * 4.5f, 1);
        int rightBefore = right.Shots, leftBefore = left.Shots;
        right.ShotRemaining = left.ShotRemaining = 1;
        rig.Tick(.7f, false, false, true);
        Assert.That(rig.ActiveAnomaly, Is.Null);
        Assert.That(rig.RateFactor(right), Is.EqualTo(1.5f));
        Assert.That(rig.RateFactor(left), Is.EqualTo(1));
        Assert.That(right.Shots - rightBefore, Is.EqualTo(1));
        Assert.That(left.Shots - leftBefore, Is.Zero);
        Assert.That(left.ShotRemaining, Is.EqualTo(.3f).Within(.001));
        rig.Tick(.5f, true, false, true);
        Assert.That(rig.RotationEnergy, Is.EqualTo(87.5f).Within(.001));
        station.State.TelekineticAngle = 180;
        rig.Tick(0, false, false, true);
        Assert.That(rig.RateFactor(left), Is.EqualTo(1.5f));
        Assert.That(rig.RateFactor(right), Is.EqualTo(1));
        Steer(center, Vector2.zero, 1, false);
        world.CollapseSiteZone(field);

        // At the seam the same point belongs to the field it approached from.
        var cold = Field(LocalAnomalyType.Stasis, origin - Vector2.right * 1.5f, 3);
        field = Field(LocalAnomalyType.Berserk, origin + Vector2.right * 1.5f, 3);
        Assert.That(world.FindOrbitZone(origin, cold), Is.SameAs(cold));
        Assert.That(world.FindOrbitZone(origin, field), Is.SameAs(field));
        Assert.That(world.FindOrbitZone(origin + Vector2.right * .01f, cold), Is.SameAs(field));
        var target = WeaponTarget();
        var movement = target.GetComponent<EnemyMovement>();
        var speed = movement.GetType().GetField("anomalySpeedMultiplier", Hidden);
        Assert.That(speed, Is.Not.Null);
        foreach (float x in new[] { -.12f, .12f, -.12f })
        {
            target.transform.position = origin + new Vector2(x, 1.6f);
            target.GetComponent<Rigidbody2D>().position = target.transform.position;
            Physics2D.SyncTransforms();
            yield return Frames(6);
            Assert.That((float)speed.GetValue(movement), Is.EqualTo(x < 0 ? .65f : 1.5f).Within(.001), "One field per enemy.");
        }
        Object.Destroy(target.gameObject);
        world.CollapseSiteZone(cold);
        rig.Tick(.4f, true, false, true);
        Assert.That(rig.ActiveAnomaly, Is.EqualTo(LocalAnomalyType.Berserk));
        Assert.That(rig.RotationEnergy, Is.EqualTo(70).Within(.001));
        setup.Equip((Part.Saw, 1, 0, 0));
        rig.Tick(0, false, false, true);
        Assert.That(rig.RateFactor(rig.Build.Items.Single()), Is.EqualTo(1));
        world.CollapseSiteZone(field);
        // Only the centroid, not the first cell or the muzzle, determines a two-cell gun's rate.
        setup.Equip((Part.Sniper, 1, 0, 1));
        field = Field(LocalAnomalyType.Berserk, origin + Vector2.right * (1.5f * rig.CellSpacing), .4f);
        rig.Tick(0, false, false, true);
        Assert.That(rig.RateFactor(rig.Build.Items.Single()), Is.EqualTo(1.5f));
        world.CollapseSiteZone(field);
        rig.Tick(0, false, false, true);
        Assert.That(rig.RateFactor(rig.Build.Items.Single()), Is.EqualTo(1));
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, -1, 0, 0));
        yield return ShowSite(player, LocalAnomalyType.Berserk);
        station.enabled = true;
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator GlitchInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckGlitch);
    }

    private static string Layout(TelekineticBuild build) => string.Join("|", build.Items
        .Select(p => $"{p.Id}/{p.Kind}/{p.Level}/{p.Position}/{p.QuarterTurns}/{p.AimSteps}")
        .Concat(build.Reserve.Select(p => $"reserve/{p.Id}/{p.Kind}/{p.Level}")));

    private static IEnumerator CheckGlitch(CharacterSpawner player)
    {
        var origin = PrepareField(player);
        var station = player.Station;
        var rig = station.Rig;
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        var world = LevelAnomalyController.Instance;
        var field = Field(LocalAnomalyType.Glitch, origin + Vector2.right * 2.35f, 2);
        void Step(float dt) => rig.Tick(dt, false, false, true);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.FR, 2, 0, 0));
        Step(7.5f);
        Assert.That(rig.GlitchWarning, Is.False, "No partner.");
        Step(.5f);
        Assert.That(rig.RateFactor(rig.Build.At(Vector2Int.right)), Is.EqualTo(1.5f));
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.FR, 2, 0, 0), (Part.DMG, 1, 1, 1));
        var gun = rig.Build.At(Vector2Int.right);
        var rate = rig.Build.At(Vector2Int.right * 2);
        var damage = rig.Build.At(Vector2Int.one);
        damage.Level = 2;
        gun.ShotRemaining = 200;
        var baseline = Layout(rig.Build);
        void Normal()
        {
            Assert.That(rig.DamageFactor(gun), Is.EqualTo(1.75f));
            Assert.That(rig.RateFactor(gun), Is.EqualTo(1.5f));
        }
        Step(6.99f);
        Assert.That(rig.GlitchWarning, Is.False);
        Step(.26f);
        Assert.That(rig.ActiveAnomaly, Is.Null, "Both modules are in Glitch, the gun and hero are outside.");
        Assert.That(world.FindOrbitZone(origin + Vector2.right * rig.CellSpacing), Is.Null);
        Assert.That(rig.GlitchWarning, Is.True);
        Normal();
        var pairs = (IList)typeof(TelekineticRig).GetField("pairs", Hidden).GetValue(rig);
        var pair = pairs[0];
        var selected = pair.GetType().GetField("Boost").GetValue(pair);
        bool boostDamage = selected == damage;
        for (int i = 0; i < 2; i++)
        {
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            float seconds = rig.CombatSeconds;
            rig.Tick(9, false, false, false);
            if (i == 0) yield return Capture("glitch-tab");
            station.Interaction.CloseConstructor();
            Assert.That(rig.CombatSeconds, Is.EqualTo(seconds));
            Assert.That(pairs[0], Is.SameAs(pair));
            Assert.That(rig.GlitchWarning, Is.True);
        }
        Step(.75f);
        Assert.That(rig.GlitchWarning, Is.False);
        Assert.That(rig.DamageFactor(gun), Is.EqualTo(boostDamage ? 2.125f : 1f));
        Assert.That(rig.RateFactor(gun), Is.EqualTo(boostDamage ? 1f : 1.75f));
        Assert.That(Layout(rig.Build), Is.EqualTo(baseline));
        Step(2.99f);
        Assert.That(pairs.Count, Is.EqualTo(1));
        Step(.01f);
        Normal();
        Assert.That(Layout(rig.Build), Is.EqualTo(baseline));

        Step(4.5f);
        Assert.That(rig.GlitchWarning, Is.True);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Move(rate, new Vector2Int(1, -1)), Is.True);
        Assert.That(rig.GlitchWarning, Is.False, "Leaving before the pulse cancels both targets.");
        Assert.That(rig.Move(rate, new Vector2Int(2, 0)), Is.True);
        station.Interaction.CloseConstructor();
        Step(.5f);
        Normal();
        Assert.That(pairs, Is.Empty, "No replacement or reroll.");
        Step(7);
        Assert.That(rig.GlitchWarning, Is.True);
        Step(1);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        float damageDuringPulse = rig.DamageFactor(gun);
        Assert.That(rig.Move(rate, new Vector2Int(1, -1)), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(1.5f));
        Assert.That(rig.DamageFactor(gun), Is.EqualTo(damageDuringPulse));
        Assert.That(rig.Move(rate, new Vector2Int(2, 0)), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(1.5f), "Returning does not reinstate the expired effect.");
        Assert.That(rig.Remove(damage), Is.True);
        Assert.That(pairs, Is.Empty);
        Assert.That(rig.Place(Part.DMG, Vector2Int.one, 1), Is.True);
        station.Interaction.CloseConstructor();
        Normal();
        Assert.That(Layout(rig.Build), Is.EqualTo(baseline));

        setup.Equip((Part.Pistol, 1, 0, 0), (Part.Knock, 1, 1, 1), (Part.FR, 2, 0, 0));
        // Move the field edge to include the single-cell KNOCK.
        world.CollapseSiteZone(field);
        field = Field(LocalAnomalyType.Glitch, origin + Vector2.right * 2, 2.5f);
        rig.Build.At(Vector2Int.one).Level = 3;
        Step(7);
        Assert.That(rig.GlitchWarning, Is.True);
        Step(1);
        Assert.That(rig.RateFactor(rig.Build.At(Vector2Int.right)), Is.EqualTo(1.75f), "Capped KNOCK III cannot be boosted.");
        world.CollapseSiteZone(field);
        Step(0);
        Assert.That(pairs, Is.Empty);
        Assert.That(rig.RateFactor(rig.Build.At(Vector2Int.right)), Is.EqualTo(1.5f));
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.FR, 2, 0, 0), (Part.DMG, 1, 1, 1), (Part.Pistol, -1, 0, 0));
        yield return ShowSite(player, LocalAnomalyType.Glitch);
        station.enabled = true;
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator GlitchSectorAndDeathInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckGlitchCleanup);
    }

    private static IEnumerator CheckGlitchCleanup(CharacterSpawner player)
    {
        var origin = PrepareField(player);
        var station = player.Station;
        var rig = station.Rig;
        new ModuleScenario(station, new EnemyHealth[0]).Equip(
            (Part.Pistol, 1, 0, 0), (Part.FR, 2, 0, 0), (Part.DMG, 1, 1, 1));
        var reserve = rig.Build.Grant(Part.Echo);
        reserve.Level = 2;
        var registry = typeof(TelekineticRig).GetField("pairs", Hidden);
        var pairs = (IList)registry.GetValue(rig);
        Field(LocalAnomalyType.Glitch, origin + Vector2.right * 2.35f, 2);
        rig.Tick(7, false, false, true);
        Assert.That(rig.GlitchWarning, Is.True);
        rig.Tick(1, false, false, true);
        Assert.That(rig.RateFactor(rig.Build.At(Vector2Int.right)), Is.Not.EqualTo(1.5f));
        var ids = rig.Build.Items.Concat(rig.Build.Reserve).Select(item => item.Id).ToArray();
        // Keep the final pose until the exit. The ordinary route reward may change one level.
        yield return CoreTestSupport.LeaveSectorViaExit();
        var run = RunStateManager.Instance;
        var choice = Object.FindFirstObjectByType<LevelChoiceManager>();
        yield return CoreTestSupport.Await(() => choice.IsChoosing);
        var afterReward = Layout(run.OrbitalStationState.Telekinetic);
        Assert.That(choice.DebugSelectFirstRule(), Is.True);
        yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning &&
            run.CurrentSector.SectorNumber == 2 && RunFlowController.Instance.Phase == RunPhase.NormalSector);
        player = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(pairs, Is.Empty, "Old sector pulse survived teardown.");
        station = player.Station;
        rig = station.Rig;
        Assert.That(rig.Build.ValidateInventory(), Is.True);
        Assert.That(Layout(rig.Build), Is.EqualTo(afterReward));
        Assert.That(rig.Build.Items.Concat(rig.Build.Reserve).Select(item => item.Id), Is.EquivalentTo(ids));
        Assert.That(rig.Build.Reserve.Single(p => p.Id == reserve.Id).Level, Is.GreaterThanOrEqualTo(2));
        Assert.That((IList)registry.GetValue(rig), Is.Empty);
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        origin = PrepareField(player);
        Field(LocalAnomalyType.Glitch, origin + Vector2.right * 2.35f, 2);
        rig.Tick(7, false, false, true);
        Assert.That(rig.GlitchWarning, Is.True);
        rig.Tick(1, false, false, true);
        pairs = (IList)registry.GetValue(rig);
        Assert.That(pairs.Count, Is.EqualTo(1));
        var health = player.SpawnedPlayer.GetComponent<PlayerHealth>();
        health.DebugInvulnerable = false;
        station.enabled = true;
        Assert.That(health.TakeDamage(100000, Vector2.left), Is.True);
        Assert.That(health.IsDead, Is.True);
        yield return CoreTestSupport.Await(() => pairs.Count == 0);
        Assert.That(station == null || !station.IsInitialized, Is.True);
    }
}
#endif
