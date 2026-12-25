#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class DirectedCombatContactTests
{
    [SetUp] public void Preserve() => CoreTestSupport.PreservePreferences();

    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
    }

    [UnityTest, Timeout(90000)]
    public IEnumerator ProductionProjectilesUseAuthoredArtAndPreserveSweptBodies()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return VerifyProjectileArtInPlayMode();
    }

    private static IEnumerator VerifyProjectileArtInPlayMode()
    {
        yield return CoreTestSupport.LoadBunker();
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MVP" &&
            Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        var player = PlayerRuntimeReference.CachedPlayer;
        var adapter = (ProductionOrbitalCombatAdapter)station.Combat;
        var config = OrbitalPresentationConfig.Active;
        station.enabled = false;
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        foreach (var enemy in EnemyHealth.ActiveInstances.ToArray()) Object.Destroy(enemy.gameObject);
        yield return null;
        BunkerDebugTools.SetGameView1600();
        adapter.DebugClearProjectiles();
        var pistol = station.Rig.Pistol;
        var shotgun = station.Rig.Shotgun;
        var sniper = station.Rig.Sniper;
        var center = (Vector2)player.transform.position;
        Assert.That(pistol.Presentation, Is.SameAs(config.PistolProjectile));
        Assert.That(shotgun.Presentation, Is.SameAs(config.ShotgunProjectile));
        Assert.That(sniper.Presentation, Is.SameAs(config.SniperProjectile));
        Assert.That(pistol.SweptBodySizeOverride, Is.EqualTo(new Vector2(.24f, .16f)));
        Assert.That(shotgun.SweptBodySizeOverride, Is.EqualTo(new Vector2(.12f, .12f)));
        Assert.That(sniper.SweptBodySizeOverride, Is.EqualTo(new Vector2(.5f, .07f)));
        Assert.That(pistol.Damage, Is.EqualTo(8f));
        Assert.That(shotgun.Damage, Is.EqualTo(7f));
        Assert.That(shotgun.Pellets, Is.EqualTo(3));
        Assert.That(sniper.Damage, Is.EqualTo(32f));
        Directory.CreateDirectory("Artifacts/GeneratedQA/ProjectileArt");
        try
        {
            Time.captureFramerate = 60;
            // Same actual constructor profiles, positions and pellet count for both visual samples.
            var oldVisual = Object.Instantiate(config.WeaponProjectilePrefab);
            oldVisual.SetActive(false);
            foreach (var t in oldVisual.GetComponentsInChildren<TrailRenderer>(true))
                t.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Materials/Orbital/Visual.mat");
            OrbitalWeaponSettings Old(OrbitalWeaponSettings source, Color tint, float time, float width, float opacity) => new()
            {
                Kind = source.Kind, ProjectileVisual = oldVisual,
                ProjectileVisualScale = source.ProjectileVisualScale, Range = source.Range,
                ProjectileSpeed = source.ProjectileSpeed, ProjectileRadius = source.ProjectileRadius,
                Pellets = source.Pellets, SpreadDegrees = source.SpreadDegrees, BodyPierces = source.BodyPierces,
                Color = tint, Presentation = new OrbitalWeaponSettings.ProjectileStyle
                { Color = tint, BodySize = source.SweptBodySizeOverride, TrailSeconds = time, TrailWidth = width, TrailOpacity = opacity }
            };
            IEnumerator CaptureVolley(OrbitalWeaponSettings first, OrbitalWeaponSettings spread, OrbitalWeaponSettings longShot, string name)
            {
                adapter.DebugClearProjectiles();
                adapter.SpawnRigDirectionalProjectile(center + new Vector2(-4.2f, 1.8f), Vector2.right, first, null, 0f, 1, 0);
                for (int i = 0; i < spread.Pellets; i++)
                {
                    float angle = Mathf.Lerp(-.5f, .5f, (float)i / (spread.Pellets - 1)) * spread.SpreadDegrees;
                    adapter.SpawnRigDirectionalProjectile(center + new Vector2(-4.2f, 0f),
                        Quaternion.Euler(0, 0, angle) * Vector2.right, spread, null, 0f, 2, 0);
                }
                for (int frame = 0; frame < 8; frame++)
                {
                    if (frame == 5)
                        adapter.SpawnRigDirectionalProjectile(center + new Vector2(-5.3f, -1.8f), Vector2.right, longShot, null, 0f, 3, 0);
                    adapter.Tick(1f / 60f);
                    yield return null;
                }
                ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ProjectileArt/" + name + ".png");
                yield return null;
            }
            yield return CaptureVolley(Old(pistol, new Color(.1f, .95f, 1f), .045f, .035f, .3f),
                Old(shotgun, new Color(.3f, 1f, .25f), .025f, .018f, .18f),
                Old(sniper, new Color(1f, .18f, .12f), .012f, .022f, .32f), "before");
            yield return CaptureVolley(pistol, shotgun, sniper, "after");
            Object.Destroy(oldVisual);
            Assert.That(pistol.ProjectileVisual, Is.SameAs(config.PistolProjectilePrefab), "Mounted pistol uses the old authored particle/trail wrapper, not the generic circle.");
            var active = station.GetComponentsInChildren<TrailRenderer>().Where(t => t.gameObject.activeInHierarchy).ToArray();
            Assert.That(active.Length, Is.GreaterThanOrEqualTo(3));
            Assert.That(pistol.SweptBodySizeOverride, Is.EqualTo(new Vector2(.24f, .16f)));
            Assert.That(shotgun.SweptBodySizeOverride, Is.EqualTo(new Vector2(.12f, .12f)));
            Assert.That(sniper.SweptBodySizeOverride, Is.EqualTo(new Vector2(.5f, .07f)));
            Assert.That(adapter.LabActiveProjectileCount, Is.GreaterThanOrEqualTo(3));
            // Pooled reuse must start the trail at the new muzzle, not the previous projectile position.
            adapter.DebugClearProjectiles();
            Vector2 nextOrigin = center + new Vector2(3f, 2f);
            adapter.SpawnRigDirectionalProjectile(nextOrigin, Vector2.right, pistol, null, 0f, 1, 0);
            var reused = station.GetComponentsInChildren<TrailRenderer>().Where(t => t.GetComponentInParent<OrbitalModuleView>() == null).ToArray();
            Assert.That(reused.Length, Is.Positive);
            Assert.That(reused.All(t => t.positionCount <= 1), Is.True, "A reused trail must be empty at the new muzzle.");
            adapter.Tick(1f / 60f);
            yield return null;
            foreach (var trail in reused)
                for (int i = 0; i < trail.positionCount; i++)
                    Assert.That(Vector2.Distance(trail.GetPosition(i), nextOrigin), Is.LessThan(2f));
            adapter.DebugClearProjectiles();

            // A short real normal-zoom gameplay take: production rig, live enemy and actual hit callback.
            var spawner = Object.FindFirstObjectByType<EnemySpawner>();
            spawner.ResumeSpawning();
            var enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/Enemies/p_Enemy_classic.prefab");
            spawner.SpawnSpecificEnemyAround(enemyPrefab, center, 4f, 5f, 4f);
            int hits = 0, authoredLiveShots = 0;
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var pooledShots = (IEnumerable)typeof(ProductionOrbitalCombatAdapter).GetField("projectiles", hidden).GetValue(adapter);
            void CountAuthored(long sequence, int id, Vector2 direction)
            {
                foreach (var shot in pooledShots)
                {
                    var type = shot.GetType();
                    if (!(bool)type.GetField("Active").GetValue(shot) || (long)type.GetField("Sequence").GetValue(shot) != sequence) continue;
                    Assert.That(type.GetField("SourcePrefab").GetValue(shot), Is.SameAs(config.PistolProjectilePrefab), "Actual fired shot uses legacy artwork.");
                    Assert.That((Vector2)type.GetField("BodySize").GetValue(shot), Is.EqualTo(new Vector2(.24f, .16f)), "Actual fired shot keeps constructor hit shape.");
                    authoredLiveShots++;
                }
            }
            adapter.ProjectileSpawned += CountAuthored;
            void CountHit(EnemyHealth enemy, float damage) { hits++; }
            adapter.Hit += CountHit;
            station.enabled = true;
            var movement = player.GetComponent<CharacterMovement2D>();
            Vector2 moveIntent = Vector2.zero;
            movement.MovementIntent = () => moveIntent;
            Time.captureFramerate = 30;
            const string frames = "Artifacts/GeneratedQA/ProjectileArt/CombatFrames";
            Directory.CreateDirectory(frames);
            try
            {
                for (int f = 0; f < 180; f++)
                {
                    var target = EnemyHealth.ActiveInstances.Where(e => e != null && !e.IsDead)
                        .OrderBy(e => ((Vector2)e.transform.position - (Vector2)player.transform.position).sqrMagnitude).FirstOrDefault();
                    station.TestRigAimWorld = target != null ? (Vector2)target.transform.position : center + Vector2.right * 5f;
                    // Normal player movement: hold range while aiming, never teleport or disable enemy contact.
                    Vector2 position = player.transform.position;
                    Vector2 delta = target != null ? (Vector2)target.transform.position - position : Vector2.right * 5f;
                    Vector2 forward = delta.normalized;
                    Vector2 tangent = new(-forward.y, forward.x);
                    Vector2 desired = (tangent + forward * Mathf.Clamp((delta.magnitude - 5f) * .8f, -1.5f, 1.5f)).normalized;
                    if (!GameplayAreaService.Instance.IsInsidePlayableArea(position + desired * 2f, 1f))
                        desired = (center - position).normalized;
                    moveIntent = desired;
                    if (f % 2 == 0) ScreenCapture.CaptureScreenshot($"{frames}/frame-{f / 2:D4}.png");
                    yield return null;
                }
                Assert.That(hits, Is.Positive, "The live pistol must hit an actual enemy during the take.");
                Assert.That(authoredLiveShots, Is.Positive, "The actual gameplay entry point must create authored projectiles.");
                Debug.Log($"[ProjectileArt] 6-second live take hit count={hits}");
            }
            finally { movement.MovementIntent = null; adapter.ProjectileSpawned -= CountAuthored; adapter.Hit -= CountHit; station.TestRigAimWorld = null; station.enabled = false; }
        }
        finally { Time.captureFramerate = 0; adapter.DebugClearProjectiles(); }
    }

    [TestCase("Dark")]
    [TestCase("Blue")]
    [TestCase("White")]
    [TestCase("BigGait")]
    public void SpiderHurtVolumeFitsWideSprite(string variant)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            $"Assets/_Project/prefabs/Enemies/p_Enemy_Spider{variant}.prefab");
        Assert.That(prefab, Is.Not.Null);
        var hurt = prefab.GetComponent<CapsuleCollider2D>();
        var physical = prefab.GetComponent<CircleCollider2D>();
        Assert.That(hurt.isTrigger, Is.True);
        Assert.That(hurt.direction, Is.EqualTo(CapsuleDirection2D.Horizontal));
        Assert.That(hurt.size.x, Is.GreaterThanOrEqualTo(1f));
        Assert.That(Mathf.Abs(hurt.offset.y), Is.LessThan(.05f));
        Assert.That(physical.radius, Is.EqualTo(.25f));
        Assert.That(physical.isTrigger, Is.False);
    }

    [UnityTest, Timeout(30000)]
    public IEnumerator DirectedShotHitsCrateOnceAndHeroContactOpensLoot()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return VerifyDirectedContactInPlayMode();
    }

    // Start the closure-bearing iterator after the EditMode-to-PlayMode domain reload.
    private static IEnumerator VerifyDirectedContactInPlayMode()
    {
        var config = AssetDatabase.LoadAssetAtPath<OrbitalPresentationConfig>(
            "Assets/_Project/Data/Orbital/OrbitalPresentationConfig.asset");
        OrbitalPresentationConfig.Configure(config);
        var runtime = new GameObject("Combat contact test");
        var combat = new ProductionOrbitalCombatAdapter(runtime.transform, null);
        var crateObject = new GameObject("Crate");
        crateObject.transform.position = new Vector3(2f, 0f);
        crateObject.AddComponent<BoxCollider2D>().isTrigger = true;
        crateObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var crate = crateObject.AddComponent<WorldBreakable>();
        var settings = OrbitalWeaponSettings.Pistol();
        settings.BodyPierces = 2;
        settings.Presentation = config.PistolProjectile;
        int brokenCount = 0;
        void CountBreak(WorldBreakable item) { if (item == crate) brokenCount++; }
        WorldBreakable.Broken += CountBreak;
        try
        {
            combat.SpawnRigDirectionalProjectile(Vector2.zero, Vector2.right, settings, null, 20f, 1, 0);
            combat.Tick(.25f);
            Assert.That(crate.IsBroken, Is.False, "Two colliders on one crate must count as one damage contact.");
            combat.SpawnRigDirectionalProjectile(Vector2.zero, Vector2.right, settings, null, 20f, 1, 0);
            combat.Tick(.25f);
            Assert.That(crate.IsBroken, Is.True, "Two directed shots must break a 40 HP crate.");
            Assert.That(brokenCount, Is.EqualTo(1));

            var bodyCrate = new GameObject("Body-contact crate");
            bodyCrate.transform.position = Vector3.right * 10f;
            bodyCrate.AddComponent<BoxCollider2D>().isTrigger = true;
            var contactBreakable = bodyCrate.AddComponent<WorldBreakable>();
            var chestObject = new GameObject("Contact chest");
            chestObject.transform.position = Vector3.right * 13f;
            chestObject.AddComponent<CircleCollider2D>().isTrigger = true;
            var chest = chestObject.AddComponent<WorldLootChest>();
            var player = new GameObject("Living hero");
            player.transform.position = Vector3.right * 8f;
            var health = player.AddComponent<PlayerHealth>();
            health.currentHealth = 100f;
            player.AddComponent<CircleCollider2D>().radius = .25f;
            var body = player.AddComponent<Rigidbody2D>();
            body.gravityScale = 0;
            yield return null;
            body.position = Vector2.right * 10f;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(contactBreakable.IsBroken, Is.True, "Walking into a crate still breaks it.");
            body.position = Vector2.right * 13f;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(chest.State, Is.EqualTo(WorldLootChest.ChestState.Opening));
            Assert.That(WorldLootRewardReel.IsActive, Is.True, "Opening uses the original reward reservation.");
            Assert.That(chest.HasInteractionPrompt, Is.False);
            chest.Interact();
            Assert.That(chest.State, Is.EqualTo(WorldLootChest.ChestState.Opening));
            chestObject.SetActive(false);
            Assert.That(WorldLootRewardReel.IsActive, Is.False, "Disabling an opening chest releases its one reservation.");
            Object.Destroy(player); Object.Destroy(chestObject); Object.Destroy(bodyCrate);
        }
        finally
        {
            WorldBreakable.Broken -= CountBreak;
            combat.Teardown();
            Object.Destroy(runtime); Object.Destroy(crateObject);
        }
    }
}
#endif