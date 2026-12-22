#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Subject42.DebugLabs;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class Workshop42BunkerTests
{
    private const string Lab = "Assets/_Project/Dev/Labs/Workshop42Full/";
    private const string ScenePath = Lab + "Workshop42Bunker.unity";
    private const string Surface = Lab + "Workshop42Surface.unity";
    private const string Previous = "Workshop42BunkerTests.Previous";
    private const string Output = "Artifacts/GeneratedQA/Workshop42Full/Walk/";
    private CharacterMovement2D player;
    private BunkerCursorInteractor cursor;
    private BunkerPanelManager panels;
    private BunkerInteractionArrow[] stations;
    private Vector2 direction;

    [UnityTearDown]
    public IEnumerator Restore()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        var path = SessionState.GetString(Previous, "unset");
        if (path == "unset") yield break;
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
        SessionState.EraseString(Previous);
        Assert.That(PlayerPrefs.IsSandboxActive, Is.False);
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator WalkAndUseStations()
    {
        var palette = AssetDatabase.LoadAssetAtPath<GameObject>(Lab + "Palette/Workshop42.prefab");
        var tiles = palette.GetComponentInChildren<Tilemap>();
        Assert.That(tiles.GetUsedTilesCount(), Is.EqualTo(96));
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Tour();
    }

    private static void StartIn(string path)
    {
        SessionState.SetString(Previous, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
        BunkerDebugTools.SetGameView1600();
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator LaunchAndReturn()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return ReturnThroughPause();
        yield return UnloadHoveredStation();
    }

    private static IEnumerator UnloadHoveredStation()
    {
        // Force the teardown order where the lift disappears before the cursor.
        var pointer = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        var arrow = Object.FindObjectsByType<BunkerInteractionArrow>(FindObjectsSortMode.None)
            .Single(a => a.Source.name == "Launch");
        pointer.UpdateHoverAt(arrow.ClickPosition);
        Assert.That(arrow.IsHovered, Is.True);
        Object.Destroy(arrow.gameObject);
        yield return null;
        Assert.That(arrow == null, Is.True);
        pointer.enabled = false;
    }

    [UnityTest, Timeout(180000)]
    public IEnumerator ExpeditionVictory()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return FinishExpedition();
    }

    private static IEnumerator FinishExpedition()
    {
        var run = RunStateManager.Instance;
        var graph = run.RouteGraph;
        for (int level = 1; level <= RunRoute.FinalSector; level++)
        {
            yield return CoreTestSupport.Await(() => Ready(Surface) && run.CurrentSector.SectorNumber == level &&
                RunFlowController.Instance is { Phase: RunPhase.NormalSector });
            Assert.That(run.RouteGraph, Is.SameAs(graph));
            Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            yield return CoreTestSupport.LeaveSectorViaExit();
            if (level == RunRoute.FinalSector) break;
            yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<SurfaceMapView>() != null);
            yield return Frames(4);
            var map = Object.FindFirstObjectByType<SurfaceMapView>();
            var options = map.GetComponentsInChildren<Button>().Where(b =>
                b.name.StartsWith("Route location ") && b.IsInteractable()).ToArray();
            Assert.That(options.Length, Is.EqualTo(run.CurrentSector.RouteNode.Next.Count));
            Click(options[0]);
            yield return Capture("NextRoute" + (level + 1));
            Click(map.GetComponentsInChildren<Button>().Single(b => b.name == "Route confirm"));
        }
        yield return CoreTestSupport.Await(() => RunFlowController.Instance.Phase == RunPhase.FinalBossCombat);
        var boss = RunFlowController.Instance.FinalBoss;
        AssertOriginalRig(boss.gameObject, AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/_Project/prefabs/Enemies/p_Boss1.prefab"));
        var hero = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
        hero.transform.position = Vector3.MoveTowards(boss.transform.position, hero.transform.position, 4f);
        Physics2D.SyncTransforms();
        yield return new WaitForSeconds(.65f);
        yield return Capture("Guardian");
        var title = Reference<TMPro.TMP_Text>(HUDManager.Instance, "bossNameText");
        Assert.That(title.textInfo.lineCount, Is.EqualTo(1), title.text);
        boss.TakeDamage(boss.CurrentHealth * .28f, boss.transform.position);
        yield return new WaitForSeconds(1.15f);
        var hp = Reference<Slider>(HUDManager.Instance, "bossHpSlider");
        Assert.That(hp.isActiveAndEnabled, Is.True);
        Assert.That(hp.normalizedValue, Is.EqualTo(boss.CurrentHealth / boss.MaxHealth).Within(.001f));
        yield return Capture("GuardianLater");
        var attack = boss.GetComponent<BossRocketAttack>();
        var animator = Reference<Animator>(attack, "animator");
        int hands = animator.GetLayerIndex("Hands1");
        Assert.That(hands, Is.GreaterThanOrEqualTo(0));
        yield return CoreTestSupport.Await(() => attack.State == BossRocketAttack.AttackState.PreparingAttack);
        // Separate the silhouettes after the chase so the whole windup is visible.
        hero.transform.position = boss.transform.position + Vector3.right * (boss.transform.position.x < 0 ? 4f : -4f);
        Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(() =>
            animator.GetCurrentAnimatorStateInfo(hands).IsName("animBossPrepareToShootIDle"));
        yield return Capture("GuardianWindup");
        yield return CoreTestSupport.Await(() => attack.PendingRocketCount > 0);
        yield return Capture("GuardianFire");
        boss.TakeDamage(boss.CurrentHealth * 2f, boss.transform.position);
        yield return CoreTestSupport.Await(() => Ready(ScenePath) && run.IsRunEnded);
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        yield return new WaitForSecondsRealtime(.55f);
        yield return Capture("VictoryReturn");
    }

    private IEnumerator Depart()
    {
        Directory.CreateDirectory(Output);
        yield return CoreTestSupport.Await(() => Ready(ScenePath));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        player = PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>();
        player.MovementIntent = () => direction;
        cursor = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        cursor.enabled = false;
        var lift = Object.FindObjectsByType<BunkerInteractionArrow>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Single(a => a.Source.name == "Launch");
        var pos = lift.Source.transform.position;
        var dt = Time.captureDeltaTime;
        try
        {
            Time.captureFramerate = 30;
            yield return Walk(pos.x, -1.5f);
            yield return Walk(pos.x, pos.y - 1.8f);
        }
        finally { Time.captureDeltaTime = dt; }
        Assert.That(cursor.TryInteractAt(lift.ClickPosition), Is.True);
        var map = Object.FindFirstObjectByType<SurfaceMapView>();
        yield return SelectFirstLocation(map);
        yield return Capture("Departure");
        Click(map.GetComponentsInChildren<Button>().Single(b => b.name == "Route confirm"));
        var picker = map.GetComponentInChildren<ExpeditionTaskPicker>();
        yield return Capture("LaunchTasks");
        Click(Reference<Button>(picker, "launchButton"));
        yield return CoreTestSupport.Await(() => Ready(Surface));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        Assert.That(RunStateManager.Instance.IsRunEnded, Is.False);
        Assert.That(ProductionAnomalySite.ActiveSites.Count, Is.EqualTo(7));
        Assert.That(ProductionExplorationSectorController.ActiveInstance.PropCount, Is.InRange(1, 20));
        yield return Capture("Yard");
    }

    private static IEnumerator ReturnThroughPause()
    {
        yield return CoreTestSupport.Await(() => EnemyHealth.ActiveInstances.Count > 0);
        yield return new WaitForSeconds(.65f);
        yield return Capture("YardCombat");
        var pause = Object.FindFirstObjectByType<PauseMenuUI>();
        pause.Pause();
        Assert.That(pause.IsPaused, Is.True);
        yield return Frames(3);
        var overview = Object.FindFirstObjectByType<PauseBuildOverview>();
        var home = Object.FindObjectsByType<Button>(FindObjectsSortMode.None).Single(b =>
            Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i =>
                b.onClick.GetPersistentTarget(i) == pause && b.onClick.GetPersistentMethodName(i) == nameof(PauseMenuUI.MainMenu)));
        Click(home);
        Assert.That(overview.IsConfirming, Is.True);
        yield return Capture("ConfirmReturn");
        Click(Reference<Button>(overview, "confirmButton"));
        yield return CoreTestSupport.Await(() => Ready(ScenePath));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        Assert.That(RunStateManager.Instance.IsRunEnded, Is.True);
        Assert.That(ProductionAnomalySite.ActiveSites, Is.Empty);
        yield return new WaitForSecondsRealtime(.55f);
        yield return Capture("BackAtLift");
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator DirectSurfaceAndWeather()
    {
        StartIn(Surface);
        yield return new EnterPlayMode();
        yield return CheckSector();
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator SubjectAndEnemyAnimations()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.Await(() => Ready(ScenePath));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        BunkerStationProgressionService.Instance.DebugSetStationLevel(BunkerStationId.Character, 3);
        var manager = Object.FindFirstObjectByType<BunkerPanelManager>();
        var actor = PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>();
        foreach (var id in new[] { CharacterId.Gera, CharacterId.DiMag, CharacterId.Vika })
        {
            manager.OpenCharacterSelection();
            yield return Frames(5);
            var window = Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w => w.IsOpen);
            Click(window.GetComponentsInChildren<BunkerSelectionCardView>()
                .Single(c => c.EntryId == id.ToString()).GetComponent<Button>());
            yield return Frames(4);
            yield return Capture("Card" + id);
            var confirm = Reference<Button>(window, "confirmButton");
            if (confirm.isActiveAndEnabled && confirm.interactable) Click(confirm);
            manager.CloseAll(false);
            yield return Frames(6);
            Assert.That(RunSelectionManager.Instance.SelectedCharacter.Id, Is.EqualTo(id));
            AssertOriginalRig(actor.gameObject, RunSelectionManager.Instance.SelectedCharacter.ProductionPrefab);
            yield return Capture("Idle" + id);
            actor.MovementIntent = () => id == CharacterId.DiMag ? Vector2.left : Vector2.right;
            yield return Frames(7);
            yield return Capture("Walk" + id);
            actor.MovementIntent = null;
        }

        yield return Depart();
        var spawn = Object.FindFirstObjectByType<EnemySpawner>();
        AssertVisualVariants(spawn);
        var hero = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(hero.SpawnedCharacterData.Id, Is.EqualTo(CharacterId.Vika));
        hero.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        var types = new[] { "classic", "Flanker", "Breacher", "Shooter", "Bomber",
            "SpiderBlue", "SpiderBigGait", "SpiderDark", "default", "Tank" };
        var enemies = new List<GameObject>();
        var silhouettes = new[] { "Walker", "Flank", "Breach", "Barrel", "Charge",
            null, null, null, "Elite", "Heavy" };
        for (int i = 0; i < types.Length; i++)
        {
            float angle = 2f * Mathf.PI * i / types.Length;
            var offset = new Vector3(Mathf.Cos(angle) * 7f, Mathf.Sin(angle) * 4f);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/prefabs/Enemies/p_Enemy_" + types[i] + ".prefab");
            var enemy = spawn.SpawnDebugEnemyAt(source, hero.SpawnedPlayer.transform.position + offset);
            if (silhouettes[i] == null) AssertOriginalRig(enemy, source);
            enemies.Add(enemy);
        }
        yield return Frames(3);
        for (int i = 0; i < enemies.Count; i++)
        {
            if (silhouettes[i] == null) AssertSpiderShell(enemies[i], types[i] == "SpiderBlue");
            else AssertSilhouette(enemies[i], silhouettes[i]);
        }
        yield return Capture("Crowd");
        yield return new WaitForSeconds(.26f);
        yield return Capture("CrowdLater");

        foreach (var (prefab, visual, x) in new[] {
            ("p_Enemy_classic_start", "Walker", -4f), ("BreakableShieldBearer", "Walker", 0f),
            ("BreakableShieldShooter", "Barrel", 4f) })
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/Enemies/" + prefab + ".prefab");
            var enemy = spawn.SpawnDebugEnemyAt(source, hero.SpawnedPlayer.transform.position + new Vector3(x, -2f));
            yield return Frames(2);
            AssertSilhouette(enemy, visual);
        }
        yield return Capture("Reinforcements");

        // Adjacent spiders can share both the material and the source texture.
        // Include a group with no other actor between them in the draw order.
        var spiderTypes = new[] { "SpiderBigGait", "SpiderDark", "SpiderBlue" };
        for (int i = 0; i < 9; i++)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/prefabs/Enemies/p_Enemy_" + spiderTypes[i / 3] + ".prefab");
            spawn.SpawnDebugEnemyAt(source, hero.SpawnedPlayer.transform.position + new Vector3((i - 4) * 2f, -4.8f));
        }
        yield return Frames(3);
        yield return Capture("SpiderGroup");
        yield return new WaitForSeconds(.3f);
        yield return Capture("SpiderGroupLater");
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator AttackAndFall()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return CheckAttacks();
    }

    private static IEnumerator CheckAttacks()
    {
        var spawn = Object.FindFirstObjectByType<EnemySpawner>();
        var hero = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>();
        ExperienceManager.Instance.AddXpGainPercent(-1f);
        var dt = Time.captureDeltaTime;
        GameObject Spawn(string type, float x, float y)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/prefabs/Enemies/p_Enemy_" + type + ".prefab");
            var enemy = spawn.SpawnDebugEnemyAt(source, hero.transform.position + new Vector3(x, y));
            enemy.GetComponent<EnemyHealth>().SetRuntimeMaxHealth(500);
            return enemy;
        }
        try
        {
            Time.captureFramerate = 30;
            var initial = hero.CurrentHealth;
            var walker = Spawn("classic", -1.65f, 0);
            var hand = walker.GetComponent<EnemyWhiteFlash>().TargetRenderer;
            yield return Capture("Approach");
            yield return CoreTestSupport.Await(() => hand.sprite.name == "WalkerStrike");
            Assert.That(hero.CurrentHealth, Is.LessThan(initial));
            hero.DebugInvulnerable = true;
            yield return Capture("Contact");
            yield return Frames(6);
            Assert.That(hand.sprite.name, Does.StartWith("Walker_"));
            Object.Destroy(walker);

            var gunner = Spawn("Shooter", -5f, 1.8f);
            var barrel = Reference<Transform>(gunner.GetComponent<Workshop42EnemyMotion>(), "prop");
            var ram = Spawn("Breacher", 8f, 2f);
            var bomber = Spawn("Bomber", 1f, 0f);
            var bomb = Reference<Transform>(bomber.GetComponent<Workshop42EnemyMotion>(), "prop");
            yield return Frames(2);
            var shot = barrel.localPosition;
            yield return Capture("Fire");
            yield return Frames(7);
            Assert.That(Vector3.Distance(shot, barrel.localPosition), Is.GreaterThan(.04f));
            Assert.That(bomb.localPosition.y, Is.GreaterThan(.08f));
            yield return Capture("Armed");
            yield return CoreTestSupport.Await(() => ram.GetComponent<EnemyWhiteFlash>().TargetRenderer.sprite.name == "BreachStrike");
            yield return Capture("Ram");
            yield return CoreTestSupport.Await(() => bomber == null);
            Object.Destroy(ram);
            Object.Destroy(gunner);
            yield return Frames(12);

            var group = new[] { Spawn("classic", -5, 2), Spawn("SpiderDark", -2, 2),
                Spawn("Flanker", 2, 2), Spawn("Tank", 5, 2) };
            yield return Frames(3);
            var spider = group[1].GetComponentInChildren<Animator>();
            Assert.That(spider.speed, Is.Positive);
            var tank = group[3].GetComponent<EnemyWhiteFlash>().TargetRenderer;
            Assert.That(tank.isVisible && tank.sprite.name.StartsWith("Heavy_"), Is.True);
            var torso = group[0].GetComponent<EnemyWhiteFlash>().TargetRenderer.transform;
            var anchor = torso.localPosition;
            yield return Capture("BeforeHit");
            foreach (var unit in group)
                unit.GetComponent<EnemyHealth>().TakeDamage(1, unit.transform.position + Vector3.left * .3f);
            yield return Frames(1);
            yield return Capture("Impact");
            Assert.That(torso.localPosition.x, Is.GreaterThan(anchor.x));
            yield return Frames(4);
            Assert.That(torso.localPosition, Is.EqualTo(anchor));
            yield return Capture("Recovered");
            foreach (var unit in group)
                unit.GetComponent<EnemyHealth>().TakeDamage(500, unit.transform.position);
            yield return Frames(1);
            yield return Capture("Fall");
            Assert.That(group.All(unit => unit == null), Is.True);
            var falls = Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)
                .Where(r => r.name == "Collapse" && r.isVisible && r.sprite != null).ToArray();
            var frames = falls.Select(r => r.sprite.name).ToArray();
            foreach (var role in new[] { "Walker", "Spider", "Flank", "Heavy" })
                Assert.That(frames.Any(n => n.StartsWith(role + "Fall_")), Is.True, role);
            yield return Capture("Folded");
            yield return Frames(6);
            Assert.That(falls.All(r => !r.gameObject.activeInHierarchy || r.sprite == null), Is.True);
            yield return Capture("AfterFall");

            var biter = Spawn("SpiderBlue", -1.6f, 0);
            var legs = biter.GetComponentInChildren<Animator>();
            var chase = biter.GetComponent<EnemyChaseMovement>();
            // Carriers temporarily hand movement off to CarrierEscapeBehaviour.
            chase.enabled = false;
            yield return Frames(2);
            Assert.That(legs.speed, Is.Positive);
            chase.enabled = true;
            initial = hero.CurrentHealth;
            hero.DebugInvulnerable = false;
            yield return Capture("SpiderApproach");
            yield return CoreTestSupport.Await(() => hero.CurrentHealth < initial && legs.speed == 0f);
            hero.DebugInvulnerable = true;
            yield return Capture("Bite");
            yield return CoreTestSupport.Await(() => legs.speed > 0f);
            yield return Capture("SpiderResume");
        }
        finally { Time.captureDeltaTime = dt; }
    }

    private static void AssertVisualVariants(EnemySpawner spawn)
    {
        using var config = new SerializedObject(spawn);
        var variants = config.FindProperty("visualVariants");
        var sources = new HashSet<GameObject>();
        for (int i = 0; i < variants.arraySize; i++)
        {
            var pair = variants.GetArrayElementAtIndex(i);
            var source = (GameObject)pair.FindPropertyRelative("source").objectReferenceValue;
            var variant = (GameObject)pair.FindPropertyRelative("variant").objectReferenceValue;
            Assert.That(source && variant, Is.True, $"Missing visual variant or source at {i}");
            Assert.That(sources.Add(source), Is.True, source.name);
            Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(variant), Is.EqualTo(source), variant.name);
            Assert.That(source.GetComponent<Workshop42EnemyMotion>(), Is.Null, source.name);
            var motion = variant.GetComponent<Workshop42EnemyMotion>();
            Assert.That(motion, Is.Not.Null, variant.name);
            Assert.That(Reference<AnimationClip>(motion, "fall"), Is.Not.Null, variant.name);
            var target = variant.GetComponent<EnemyWhiteFlash>().TargetRenderer;
            Assert.That(target && target.gameObject.activeSelf, Is.True, variant.name);
        }
    }

    private static void AssertSilhouette(GameObject enemy, string role)
    {
        Assert.That(enemy.GetComponent<Workshop42EnemyMotion>().isActiveAndEnabled, Is.True, enemy.name);
        Assert.That(enemy.GetComponentsInChildren<SpriteRenderer>().Any(r => r.isVisible && r.sprite != null &&
            r.sprite.name.StartsWith(role + "_") && AssetDatabase.GetAssetPath(r.sprite) == Lab + "Mobs/Silhouettes.png"),
            Is.True, enemy.name + " missing visible " + role);
    }

    private static void AssertSpiderShell(GameObject enemy, bool blue = false)
    {
        Assert.That(enemy.GetComponent<Workshop42EnemyMotion>().isActiveAndEnabled, Is.True, enemy.name);
        var body = enemy.GetComponent<EnemyWhiteFlash>().TargetRenderer;
        Assert.That(body.isVisible, Is.True, enemy.name);
        var shell = blue ? "BlueSpiderCarapace" : "SpiderCarapace";
        Assert.That(AssetDatabase.GetAssetPath(body.sharedMaterial), Is.EqualTo(Lab + "Mobs/" + shell + ".mat"));
        Assert.That(body.sharedMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/2D/Sprite-Lit-Default"));
        Assert.That(body.sprite, Is.Not.Null, enemy.name);
        Assert.That(body.color.a, Is.EqualTo(1f), enemy.name);
    }

    private static void AssertOriginalRig(GameObject actor, GameObject prefab)
    {
        var source = prefab.GetComponentsInChildren<Animator>(true)
            .Select(a => a.runtimeAnimatorController).Where(c => c != null).ToArray();
        Assert.That(actor.GetComponentsInChildren<Animator>().Any(a =>
            a.isActiveAndEnabled && source.Contains(a.runtimeAnimatorController)), Is.True, prefab.name);
    }

    private IEnumerator CheckSector()
    {
        Directory.CreateDirectory(Output);
        yield return CoreTestSupport.Await(() => Ready(Surface) && Object.FindFirstObjectByType<SurfaceMapView>() != null);
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        var map = Object.FindFirstObjectByType<SurfaceMapView>();
        yield return Frames(4);
        yield return SelectFirstLocation(map);
        yield return Capture("DirectRoute");
        Click(map.GetComponentsInChildren<Button>().Single(b => b.name == "Route confirm"));
        var world = Object.FindFirstObjectByType<LevelModifiersApplier>();
        yield return CoreTestSupport.Await(() => world.IsInitialized);
        player = PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>();
        // The last weather sample must still show gameplay, even on a high pressure route.
        player.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        ExperienceManager.Instance.AddXpGainPercent(-1f); // Keep reward selection from pausing the weather samples.
        AssertOriginalRig(player.gameObject, Object.FindFirstObjectByType<CharacterSpawner>()
            .SpawnedCharacterData.ProductionPrefab);
        foreach (var site in ProductionAnomalySite.ActiveSites)
        {
            var fill = site.transform.Find("Territory tint").GetComponent<MeshRenderer>();
            Assert.That(fill.enabled && fill.sharedMaterial.shader.isSupported, Is.True, site.DebugZoneName);
            Assert.That(fill.sharedMaterial.shader.name, Is.EqualTo("Workshop42/Signal floor"));
        }

        var dt = Time.captureDeltaTime;
        try
        {
            Time.captureFramerate = 30;
            player.MovementIntent = () => direction;
            direction = Vector2.right;
            yield return Frames(8);
            yield return Capture("Running");
            yield return Frames(4);
            yield return Capture("RunningLater");
            yield return Frames(42);
            direction = Vector2.zero;
            var spawner = Object.FindFirstObjectByType<EnemySpawner>();
            var prefab = spawner.FindDebugEnemyPrefab(EnemySpawner.DebugEnemyArchetype.Basic);
            var bot = spawner.SpawnDebugEnemyAt(prefab, player.transform.position + new Vector3(3, 2));
            var health = bot.GetComponent<EnemyHealth>();
            yield return Frames(2);
            AssertSilhouette(bot, "Walker");
            health.TakeDamage(1, bot.transform.position);
            yield return Frames(2);
            AssertVisibleBurst("BloodDrop");
            yield return Capture("BloodDrop");
            health.TakeDamage(health.MaxHealth, bot.transform.position);
            yield return Frames(3);
            AssertVisibleBurst("BloodBurst");
            yield return Capture("BloodBurst");
            foreach (var id in new[] { WorldRuleType.Rain, WorldRuleType.Wind, WorldRuleType.Snow,
                         WorldRuleType.Golden, WorldRuleType.Darkness, WorldRuleType.Condensation })
            {
                var rule = AssetDatabase.LoadAssetAtPath<WorldRuleData>($"Assets/_Project/Data/World/Rules/WorldRule_{id}.asset");
                Assert.That(rule, Is.Not.Null);
                Assert.That(world.DebugApplyCaptureWorldRule(rule), Is.True);
                yield return Frames(42);
                Assert.That(WorldRuleController.Instance.ActiveRule, Is.SameAs(rule));
                Assert.That(Time.timeScale, Is.Positive);
                if (id == WorldRuleType.Snow)
                {
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/_Project/prefabs/Enemies/p_Enemy_SpiderDark.prefab");
                    var spider = spawner.SpawnDebugEnemyAt(source, player.transform.position + new Vector3(-6f, 1f));
                    var flash = spider.GetComponent<EnemyWhiteFlash>();
                    spider.GetComponent<EnemyHealth>().TakeDamage(1, spider.transform.position);
                    yield return new WaitForSecondsRealtime(flash.FlashDuration + .05f);
                    AssertSpiderShell(spider);
                }
                if (id == WorldRuleType.Darkness)
                {
                    foreach (var (kind, offset) in new[] {
                        ("Blue", new Vector3(-7f, 2f)), ("Dark", new Vector3(-4f, -2f)), ("BigGait", new Vector3(2.4f, 1f)) })
                    {
                        var spider = AssetDatabase.LoadAssetAtPath<GameObject>(
                            $"Assets/_Project/prefabs/Enemies/p_Enemy_Spider{kind}.prefab");
                        var actor = spawner.SpawnDebugEnemyAt(spider, player.transform.position + offset);
                        yield return Frames(3);
                        var eyes = Reference<GameObject>(actor.GetComponent<DarknessEnemyMarker>(), "fallbackEyes");
                        Assert.That(eyes.activeInHierarchy, Is.True, kind);
                        var original = Reference<GameObject>(spider.GetComponent<DarknessEnemyMarker>(), "fallbackEyes");
                        Assert.That(eyes.transform.localPosition, Is.EqualTo(original.transform.localPosition), kind);
                        AssertSpiderShell(actor, kind == "Blue");
                    }
                }
                yield return Capture("Weather" + id);
                yield return Frames(4);
                yield return Capture("Later" + id);
                Assert.That(RunStateManager.Instance.IsRunEnded, Is.False);
                Assert.That(player.isActiveAndEnabled, Is.True);
            }
        }
        finally
        {
            Time.captureDeltaTime = dt;
            if (player != null) player.MovementIntent = null;
        }
    }

    private static void AssertVisibleBurst(string effect)
    {
        Assert.That(Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Any(ps =>
            ps.name.StartsWith(effect) && ps.particleCount > 0 && ps.GetComponent<ParticleSystemRenderer>().isVisible),
            Is.True, effect);
    }

    private static bool Ready(string path) => SceneManager.GetActiveScene().path == path &&
        ProductionSceneComposition.Active != null && ProductionSceneComposition.Active.IsReady &&
        !SceneTransitionOverlay.IsTransitioning;

    private IEnumerator Tour()
    {
        Assert.That(ProductionSceneComposition.Active.gameObject.scene.path, Is.EqualTo(ScenePath));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        yield return CoreTestSupport.Await(() => ProductionSceneComposition.Active.IsReady &&
            Object.FindFirstObjectByType<BunkerPlayerLoadoutController>().IsReady && !SceneTransitionOverlay.IsTransitioning);
        Directory.CreateDirectory(Output);
        player = PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>();
        panels = BunkerContext.Instance.Panels;
        cursor = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        stations = Object.FindObjectsByType<BunkerInteractionArrow>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Assert.That(stations.Select(a => a.Source).Distinct().Count(), Is.EqualTo(10));
        Assert.That(stations.Length, Is.EqualTo(10));
        var dt = Time.captureDeltaTime;
        try
        {
            Time.captureFramerate = 30;
            player.MovementIntent = () => direction;
            cursor.enabled = false; // Drive the normal cursor router without the desktop mouse competing.
            yield return Frames(32);
            yield return Capture("Hub");
            var cat = Object.FindFirstObjectByType<CatPetInteractable>();
            yield return Walk(cat.transform.position.x + 1, cat.transform.position.y);
            Assert.That(player.GetComponent<PlayerInteractor>().GetCurrentInteractable(), Is.SameAs(cat));
            cat.Interact();
            yield return Frames(12);
            Assert.That(cat.GetComponent<CatWanderController>().State, Is.EqualTo(CatWanderController.CatState.Interacting));
            yield return Capture("Pet");
            yield return Visit("Launch");
            yield return Visit("Escape");
            yield return Visit("Operator");
            yield return Walk(26, -1.5f);
            yield return Capture("Cryo");
            yield return Frames(23);
            yield return Capture("CryoLater");
            yield return Visit("Anomalies");
            yield return Visit("Subjects");
            yield return Walk(-27, -1.5f);
            yield return Capture("Workshop");
            yield return Visit("Armory");
            yield return Visit("Improvements");
            yield return Walk(-23, -1.5f);
            yield return Walk(-23, -18);
            yield return Walk(-27, -18);
            yield return Capture("Arcade");
            yield return Visit("Pinball", -18);
            yield return Visit("Orbital Slot", -18);
            yield return Visit("Roulette", -18);
            yield return Walk(0, -18);
            yield return Capture("Lounge");
            yield return Walk(0, -1.5f);
            yield return Capture("Return");
            BunkerNotificationManager.Instance.ShowInfo("interaction.escape");
            yield return Frames(12);
            yield return Capture("Notification");
            yield return Walk(0, -19);
            yield return Walk(25, -19);
            yield return Frames(180);
            yield return Capture("Gallery");
            var target = Object.FindFirstObjectByType<Subject42.Bunker.Gallery.EnemyGalleryController>();
            var ball = Object.FindObjectsByType<BallRollVisual>(FindObjectsSortMode.None)
                .OrderBy(b => Mathf.Abs(b.transform.position.x - target.transform.position.x)).First();
            int page = target.CurrentIndex;
            ball.Kick(target.transform.position - ball.transform.position, ball.maxPower);
            yield return Frames(35);
            Assert.That(target.CurrentIndex, Is.Not.EqualTo(page));
            yield return Capture("GalleryNext");
            var pause = Object.FindFirstObjectByType<PauseMenuUI>();
            pause.Pause();
            Assert.That(pause.IsPaused, Is.True);
            yield return Capture("Pause");
            pause.OpenSettings();
            var settings = pause.GetComponentInChildren<AudioSettingsPanel>();
            Assert.That(settings.IsOpen, Is.True);
            yield return Capture("Settings");
            settings.Close();
            pause.Resume();
            Assert.That(pause.IsPaused || settings.IsOpen, Is.False);
        }
        finally
        {
            player.MovementIntent = null;
            cursor.enabled = true;
            Time.captureDeltaTime = dt;
        }
    }

    private IEnumerator Visit(string name, float aisle = -1.5f)
    {
        var arrow = stations.Single(a => a.Source.name == name);
        var source = (IBunkerInteractable)arrow.Source;
        Vector2 pos = arrow.Source.transform.position;
        yield return Walk(pos.x, aisle);
        yield return Walk(pos.x, pos.y - 1.8f);
        Assert.That(arrow.IsVisible && arrow.Visual.isVisible, Is.True, name);
        Assert.That(player.GetComponent<PlayerInteractor>().GetCurrentInteractable(), Is.SameAs(source), name);
        cursor.UpdateHoverAt(arrow.ClickPosition);
        Assert.That(arrow.IsHovered, Is.True, name);
        Assert.That(cursor.TryInteractAt(arrow.ClickPosition), Is.True, name);
        yield return Frames(16);
        Assert.That(panels.IsAnyPanelOpen, Is.True, name);
        Assert.That(cursor.TryInteractAt(pos + Vector2.up), Is.False, name);
        if (arrow.Source is MissionProvider desk && !desk.GetMission().AvailableInProduction)
        {
            Assert.That(desk.HasActionableMission, Is.False);
            var panel = Object.FindFirstObjectByType<BunkerMissionPanel>();
            var body = panel.transform.Find("Body").GetComponent<TMPro.TMP_Text>();
            Assert.That(body.preferredHeight, Is.LessThanOrEqualTo(body.rectTransform.rect.height));
            Assert.That(body.textInfo.lineCount, Is.GreaterThan(1));
            var action = Reference<Button>(panel, "actionButton");
            Assert.That(action.gameObject.activeInHierarchy, Is.False);
            Assert.That(MetaProgressionManager.Instance.Missions.Accept(desk.GetMission().MissionId), Is.False);
        }
        if (name == "Roulette")
        {
            var fade = Object.FindFirstObjectByType<RouletteWheelGraphic>().GetComponentInParent<CanvasGroup>();
            yield return CoreTestSupport.Await(() => fade.alpha >= 1f);
            yield return null; // Let the camera apply the final focus in LateUpdate.
        }
        yield return Capture(name);
        yield return UseStation(name);
        panels.CloseAll(false);
        yield return Frames(6);
        Assert.That(arrow.IsVisible, Is.True, name);
        Assert.That(cursor.TryInteractAt(pos + Vector2.up), Is.True, name + " body");
        yield return Frames(4);
        Assert.That(panels.IsAnyPanelOpen, Is.True, name);
        panels.CloseAll(false);
        yield return Frames(5);
        yield return Walk(pos.x, aisle);
    }

    private static T Reference<T>(Component owner, string field) where T : Object
    {
        using var serialized = new SerializedObject(owner);
        return (T)serialized.FindProperty(field).objectReferenceValue;
    }

    private static IEnumerator SelectFirstLocation(SurfaceMapView map)
    {
        var first = map.GetComponentsInChildren<Button>().First(b => b.name.StartsWith("Route location ") && b.IsInteractable());
        // A newly enabled route can have interactable buttons before its canvas accepts pointer hits.
        // Wait for this exact button, never skip to another node or invoke its action directly.
        float deadline = Time.realtimeSinceStartup + 2f;
        do
        {
            yield return null;
            if (RaycastButton(first, out _) == first) break;
        } while (Time.realtimeSinceStartup < deadline);
        Click(first);
    }

    // Test the visible face of the control, including any artwork layered over it.
    private static Button RaycastButton(Button button, out PointerEventData pointer)
    {
        Canvas.ForceUpdateCanvases();
        var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
        var rect = (RectTransform)button.transform;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        pointer = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
            button = PointerEventData.InputButton.Left
        };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        return hits.Count == 0 ? null : hits[0].gameObject.GetComponentInParent<Button>();
    }

    private static PointerEventData PointAt(Button button)
    {
        var hit = RaycastButton(button, out var pointer);
        Assert.That(hit, Is.SameAs(button), $"{button.name} at {pointer.position} on {Screen.width}x{Screen.height}");
        return pointer;
    }

    private static void Click(Button button)
    {
        Assert.That(button.IsInteractable(), Is.True, button.name);
        button.OnPointerClick(PointAt(button));
    }

    private static Button CabinetAction(ArcadeMinigame cabinet)
    {
        var face = Reference<Sprite>(cabinet, "actionSprite");
        Assert.That(face, Is.Not.Null);
        return Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
            .Single(button => button.targetGraphic is Image image && image.sprite == face);
    }

    private static IEnumerator UseStation(string name)
    {
        // The lab copies the player's profile. A completed project, an unlocked roster
        // or a prize awaiting the next run can legitimately remove an action.
        var wallet = CurrencyManager.Instance;
        switch (name)
        {
            case "Launch":
                var map = Object.FindFirstObjectByType<SurfaceMapView>();
                yield return SelectFirstLocation(map);
                yield return Capture("RouteBriefing");
                Click(map.GetComponentsInChildren<Button>().Single(b => b.name == "Route confirm"));
                var picker = map.GetComponentInChildren<ExpeditionTaskPicker>();
                Assert.That(picker.isActiveAndEnabled, Is.True);
                yield return Capture("Tasks");
                Click(Reference<Button>(picker, "backButton"));
                Assert.That(picker.gameObject.activeSelf, Is.False);
                break;
            case "Escape":
                var meta = MetaProgressionManager.Instance;
                if (meta.EscapeProtocolFunded || meta.EscapeProtocolCompleted) break;
                int stage = meta.CurrentEscapeStage;
                int cost = meta.EscapeProtocol.Stages[stage].cost - meta.GetEscapeInvestment(stage);
                int cores = wallet.TotalCores;
                Click(Reference<Button>(Object.FindFirstObjectByType<EscapeProtocolView>(), "investButton"));
                Assert.That(wallet.TotalCores, Is.EqualTo(cores - cost));
                Assert.That(meta.IsEscapeStageCompleted(stage), Is.True);
                yield return Capture("EscapeInvested");
                break;
            case "Armory":
            case "Subjects":
                var window = Object.FindFirstObjectByType<BunkerSelectionWindow>();
                var locked = window.GetComponentsInChildren<BunkerSelectionCardView>()
                    .FirstOrDefault(card => Reference<GameObject>(card, "lockedOverlay").activeSelf);
                if (locked == null) break;
                Click(locked.GetComponent<Button>());
                Assert.That(Reference<GameObject>(locked, "selectedFrame").activeSelf, Is.True);
                Assert.That(Reference<Button>(window, "confirmButton").gameObject.activeInHierarchy, Is.False);
                yield return Capture(name + "Locked");
                break;
            case "Anomalies":
            case "Improvements":
                var selection = Object.FindFirstObjectByType<BunkerSelectionWindow>();
                foreach (var card in selection.GetComponentsInChildren<BunkerSelectionCardView>())
                    PointAt(card.GetComponent<Button>());
                if (name == "Anomalies") break;
                var item = Reference<BunkerProgressionView>(selection, "itemProgression");
                var upgrade = Reference<Button>(item, "upgradeButton");
                if (!upgrade.isActiveAndEnabled || !upgrade.interactable) break;
                int gold = wallet.TotalGold;
                var pointer = PointAt(upgrade);
                ExecuteEvents.Execute(upgrade.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                yield return Frames(8);
                ExecuteEvents.Execute(upgrade.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                Assert.That(wallet.TotalGold, Is.LessThan(gold));
                yield return Capture("ImprovementsInvested");
                break;
            case "Pinball":
                var pinball = Object.FindFirstObjectByType<AnomalyPinball>();
                Click(CabinetAction(pinball));
                Assert.That(pinball.ActiveBallCount, Is.Positive);
                yield return Frames(15);
                yield return Capture("PinballLaunch");
                break;
            case "Orbital Slot":
                if (OrbitalSlotMachine.Pending != OrbitalSlotSymbol.None) break;
                var slot = Object.FindFirstObjectByType<BunkerOrbitalSlotPanel>();
                var spin = Reference<Button>(slot, "spinButton");
                var reward = Reference<TMPro.TMP_Text>(slot, "rewardText");
                var pending = Reference<GameObject>(slot, "pendingBanner");
                Assert.That(spin.interactable, Is.True);
                Click(spin);
                Assert.That(spin.interactable, Is.False);
                Assert.That(reward.text, Is.Empty);
                yield return CoreTestSupport.Await(() => spin.interactable || pending.activeSelf);
                Assert.That(reward.text, Is.Not.Empty);
                yield return Capture("SlotResult");
                break;
            case "Roulette":
                var roulette = Object.FindFirstObjectByType<EuropeanRoulette>();
                var wager = CabinetAction(roulette);
                Click(wager);
                Assert.That(roulette.Session.Spinning, Is.True);
                yield return Frames(12);
                yield return Capture("RouletteSpinning");
                Click(wager);
                Assert.That(roulette.Session.Spinning, Is.False);
                Assert.That(roulette.Session.LastNumber, Is.EqualTo(roulette.DisplayedBallNumber));
                yield return Capture("RouletteResult");
                break;
        }
    }

    private IEnumerator Walk(float x, float y)
    {
        var body = player.GetComponent<Rigidbody2D>();
        var goal = new Vector2(x, y);
        for (int step = 0; step < 300; step++)
        {
            Vector2 remaining = goal - body.position;
            if (remaining.magnitude < .18f) break;
            direction = Vector2.ClampMagnitude(remaining * .58f, 1f);
            yield return null;
        }
        direction = Vector2.zero;
        yield return Frames(12);
        if (Vector2.Distance(goal, body.position) > .5f) yield return Capture("Blocked");
        Assert.That(Vector2.Distance(goal, body.position), Is.LessThan(.5f), $"Stuck at {body.position}, goal {goal}");
    }

    private static IEnumerator Frames(int count)
    {
        while (count-- > 0) yield return null;
    }

    private static IEnumerator Capture(string name)
    {
        ScreenCapture.CaptureScreenshot(Output + name + ".png");
        yield return Frames(3);
    }
}
#endif
