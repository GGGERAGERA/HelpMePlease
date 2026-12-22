#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;

public sealed partial class TelekineticVisualCorrectionTests
{
    // GDD §12.4. Hold the route and inventory constant. These runs measure exposure,
    // not whether a player would choose to turn or spend a dash.
    [UnityTest, Timeout(150000)] public IEnumerator SameInventoryAndFlank() => CompareLayouts(false);
    [UnityTest, Timeout(150000)] public IEnumerator SameInventoryAcrossBerserk() => CompareLayouts(true);

    private enum GunLayout { Cross, Battery, AimedCross }

    private static IEnumerator CompareLayouts(bool fury)
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        var previous = Time.captureDeltaTime;
        GameplayRandom.Begin(49);
        try
        {
            yield return SelectVika();
            var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
            starter.StartRun(starter.transform);
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
                && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
            yield return CoreTestSupport.SelectInitialRouteNode();
            Time.captureFramerate = 25;
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            foreach (var enemy in EnemyHealth.ActiveInstances.ToArray()) Object.Destroy(enemy.gameObject);
            yield return null;
            var player = Object.FindFirstObjectByType<CharacterSpawner>();
            var build = player.Station.Rig.Build;
            for (int i = 0; i < 3; i++) build.Grant(Part.Pistol);
            for (int i = 0; i < 4; i++) build.Grant(Part.FR);
            var inventory = build.Items.Concat(build.Reserve).ToArray();
            Assert.That(inventory.Length, Is.EqualTo(8));

            var exit = ProductionSectorExit.ActiveExits.Single();
            Vector2 goal = exit.transform.position;
            Vector2 fromCenter = goal - (Vector2)GameplayAreaService.Instance.PlayableArea.bounds.center;
            var forward = Mathf.Abs(fromCenter.x) >= Mathf.Abs(fromCenter.y)
                ? Vector2.right * Mathf.Sign(fromCenter.x) : Vector2.up * Mathf.Sign(fromCenter.y);
            var side = Vector2.Perpendicular(forward);
            if (Vector2.Dot(fromCenter, side) > 0) side = -side;
            Vector2 start = goal - forward * 10;
            // This exit can border Glitch. A receiver inside an existing field keeps it
            // until it crosses the boundary, even if a smaller field is placed on top.
            var corridor = new Bounds(start + forward * 5 + side * 2, new Vector3(16, 16, 10));
            foreach (var zone in Object.FindObjectsByType<LocalAnomalyZone>(FindObjectsSortMode.None))
                if (zone.FocusArea != null && zone.FocusArea.bounds.Intersects(corridor))
                    LevelAnomalyController.Instance.CollapseSiteZone(zone);
            if (fury) Field(LocalAnomalyType.Berserk, start + forward * 5, 3, 3);
            int index = 0;
            foreach (var layout in new[] { GunLayout.Cross, GunLayout.Battery, GunLayout.Battery, GunLayout.Cross, GunLayout.AimedCross })
            {
                if (fury && layout == GunLayout.AimedCross) break;
                bool detour = fury && index >= 2;
                Assert.That(exit.IsAvailable, Is.False, "Measure arrival before the exit opens");
                PrepareLayout(player.Station, layout);
                Assert.That(build.Items, Is.EquivalentTo(inventory));
                yield return ApproachExit(player, start, forward, side, goal, layout, index++, fury, detour);
            }
        }
        finally
        {
            Time.captureDeltaTime = previous;
            GameplayRandom.End();
        }
    }

    private static void PrepareLayout(OrbitalStationRuntime station, GunLayout layout)
    {
        var rig = station.Rig;
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        rig.AutoRotate = false;
        if (layout != GunLayout.AimedCross)
        {
            foreach (var gun in rig.Build.Items.Where(i => i.IsWeapon))
                Assert.That(rig.TurnWeapon(gun, -gun.AimSteps), Is.True);
            StowAll(rig);
            if (layout == GunLayout.Battery) InstallBattery(rig);
            else
            {
                foreach (var side in TelekineticBuild.Sides)
                {
                    Assert.That(rig.Place(Part.FR, side), Is.True);
                    Assert.That(rig.Place(Part.Pistol, side * 2), Is.True);
                }
            }
        }
        foreach (var gun in rig.Build.Items.Where(i => i.IsWeapon))
        {
            if (layout == GunLayout.AimedCross)
                Assert.That(rig.TurnWeapon(gun, -Mathf.RoundToInt(gun.Heading / 45)), Is.True);
            if (layout != GunLayout.Cross)
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(gun.Heading, 0)), Is.LessThan(.01f));
        }
        station.Interaction.CloseConstructor();
    }

    private static void InstallBattery(TelekineticRig rig)
    {
        // Build outwards so every intermediate board is connected to the core.
        Assert.That(rig.Place(Part.FR, Vector2Int.right), Is.True);
        foreach (int sign in new[] { 1, -1 })
        {
            var inner = new Vector2Int(1, sign);
            var corner = inner * 2;
            Assert.That(rig.Place(Part.Pistol, inner), Is.True);
            Assert.That(rig.TurnWeapon(rig.Build.At(inner), -sign), Is.True);
            Assert.That(rig.Place(Part.FR, new Vector2Int(2, sign)), Is.True);
            Assert.That(rig.Place(Part.Pistol, corner), Is.True);
            Assert.That(rig.TurnWeapon(rig.Build.At(corner), -sign), Is.True);
        }
        Assert.That(rig.Place(Part.FR, new Vector2Int(1, 2)), Is.True);
    }

    private static EnemyHealth Pursuer(Vector2 at)
    {
        var enemy = WeaponTarget();
        AlignEnemy(enemy, at);
        // Keep real chase and collision damage, suppress drops and level-up pauses.
        var policy = enemy.gameObject.AddComponent<LabEnemyDummy>();
        policy.Initialize();
        policy.Invulnerable = false;
        policy.ApplyMode(LabEnemyDummyMode.NormalAi);
        return enemy;
    }

    private static IEnumerator ApproachExit(CharacterSpawner player, Vector2 start, Vector2 forward, Vector2 side,
        Vector2 goal, GunLayout layout, int index, bool fury, bool detour)
    {
        var station = player.Station;
        var rig = station.Rig;
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        var movement = body.GetComponent<CharacterMovement2D>();
        var health = body.GetComponent<PlayerHealth>();
        station.State.TelekineticAngle = Vector2.SignedAngle(Vector2.right, forward);
        body.position = start;
        body.transform.position = start;
        body.linearVelocity = Vector2.zero;
        movement.MovementIntent = () => Vector2.zero;
        Physics2D.SyncTransforms();
        station.GetComponent<OrbitalCenterShift>().Refresh();
        yield return Frames(18); // Expire the previous contact's invulnerability and settle the camera.
        health.Heal(health.MaxHealth);
        ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
        foreach (var item in rig.Build.Items) item.ShotRemaining = 0;
        Assert.That(EnemyHealth.ActiveInstances, Is.Empty);
        Assert.That(rig.ActiveAnomaly, Is.Null);
        var guns = rig.Build.Items.Where(item => item.IsWeapon).ToArray();
        var baseline = guns.Select(rig.RateFactor).ToArray();
        float boostSeconds = 0;

        var front = new[] { -2, -1, 0, 1, 2 }.Select(lane =>
            Pursuer(start + forward * 7 + side * lane * rig.CellSpacing)).ToArray();
        var flank = Pursuer(start + side * 3.6f);
        var path = detour ? new[] { start + side * 4, goal + side * 4, goal } : new[] { goal };
        float duration = 0, distance = 0, inside = 0, nearest = float.MaxValue;
        int shots = rig.ShotsFired;
        string route = !fury ? "plain" : detour ? "around" : "through";
        string name = $"layout-{route}-{index}-{layout}";
        Directory.CreateDirectory("Artifacts/GeneratedQA/Demo8");
        int frame = 0;
        foreach (var target in path)
        {
            movement.MovementIntent = () => (target - body.position).normalized;
            while (Vector2.Distance(body.position, target) > .3f)
            {
                Assert.That(frame++, Is.LessThan(180), $"{name} stalled at {body.position}, target {target}");
                if (frame == 10 || frame == 30)
                    ScreenCapture.CaptureScreenshot($"Artifacts/GeneratedQA/Demo8/{name}-{frame}.png");
                var before = body.position;
                yield return null;
                distance += Vector2.Distance(body.position, before);
                duration += Time.deltaTime;
                if (rig.ActiveAnomaly == LocalAnomalyType.Berserk) inside += Time.deltaTime;
                for (int i = 0; i < guns.Length; i++)
                    if (rig.RateFactor(guns[i]) > baseline[i]) boostSeconds += Time.deltaTime;
                foreach (var enemy in front)
                    if (enemy != null && !enemy.IsDead)
                        nearest = Mathf.Min(nearest, Vector2.Distance(body.position, enemy.transform.position));
            }
        }
        movement.MovementIntent = () => Vector2.zero;
        int kills = front.Count(e => e == null || e.IsDead);
        bool covered = flank == null || flank.IsDead;
        Debug.Log($"[Layouts] {name} distance={distance:F2} time={duration:F2} berserk={inside:F2} boostedGunSeconds={boostSeconds:F2} " +
            $"nearest={nearest:F2} front={kills}/5 flankKilled={covered} damage={health.MaxHealth-health.CurrentHealth:F0} shots={rig.ShotsFired-shots}");
        Assert.That(inside > 0, Is.EqualTo(fury && !detour));
        Assert.That(boostSeconds > 0, Is.EqualTo(fury && !detour), "Check the guns separately from the hero");
        if (!fury)
        {
            Assert.That(covered, Is.EqualTo(layout == GunLayout.Cross), "Coverage of the unguarded flank");
            if (layout == GunLayout.Cross) Assert.That(kills, Is.LessThan(4));
            else Assert.That(kills, Is.GreaterThanOrEqualTo(4));
        }
        Assert.That(rig.ShotsFired, Is.GreaterThan(shots));
        Assert.That(health.IsDead, Is.False);
        foreach (var enemy in EnemyHealth.ActiveInstances.ToArray()) Object.Destroy(enemy.gameObject);
        yield return null;
    }
}
#endif
