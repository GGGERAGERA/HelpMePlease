#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public sealed partial class TelekineticVisualCorrectionTests
{
    // GDD 4.2 (2026-12-23): actual production aiming follows the pointer immediately, including after a pause.
    [UnityTest, Timeout(90000)] public IEnumerator DirectedAimInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.Await(() => Object.FindObjectsByType<SurfaceRouteNode>(FindObjectsSortMode.None)
            .Any(n => n.GetComponentInChildren<UnityEngine.UI.Button>() != null));
        var routeNode = Object.FindObjectsByType<SurfaceRouteNode>(FindObjectsSortMode.None)
            .First(n => n.GetComponentInChildren<UnityEngine.UI.Button>() != null);
        var routeButton = routeNode.GetComponentInChildren<UnityEngine.UI.Button>();
        var routeRim = (SurfaceMapPlate)typeof(SurfaceRouteNode).GetField("badge", Hidden).GetValue(routeNode);
        Color normalRim = routeRim.color;
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        UnityEngine.EventSystems.ExecuteEvents.Execute(routeButton.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
        yield return null;
        Assert.That((Color32)routeRim.color, Is.EqualTo(Subject42UITheme.Cyan), "Available route must visibly highlight on real pointer enter.");
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/RouteUx");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/RouteUx/route-hover.png"); yield return null;
        UnityEngine.EventSystems.ExecuteEvents.Execute(routeButton.gameObject, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerExitHandler);
        yield return null;
        Assert.That(routeRim.color, Is.EqualTo(normalRim), "Exit restores the available route, not a selection.");
        yield return CoreTestSupport.SelectInitialRouteNode();
        // Route selection can rebuild station state on the same frame.
        yield return null;
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<CharacterSpawner>()?.Station is { IsInitialized: true } ready
            && ready.Rig != null && ready.State.Telekinetic != null && ready.Rig.HasWeapon);
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var station = player.Station;
        var rig = station.Rig;
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        var aim = typeof(OrbitalStationRuntime).GetProperty("TestRigAimWorld");
        Assert.That(aim, Is.Not.Null, "Production must accept a world-pointer sample, independent of Q/E.");
        Assert.That(rig, Is.Not.Null);
        Assert.That(station.State.Telekinetic.Items.Count, Is.EqualTo(1));
        var gun = station.State.Telekinetic.Items[0];
        Assert.That(gun.Kind, Is.EqualTo(TelekineticPart.Pistol));
        var mount = rig.Construction.Find(TelekineticBuild.Label(gun.Kind) + " #" + gun.Id);
        Assert.That(mount, Is.Not.Null);
        try
        {
            station.State.TelekineticAngle = 0;
            aim.SetValue(station, (Vector2)station.Owner.Transform.position + Vector2.up * 10);
            yield return null;
            yield return null;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, 90)), Is.LessThan(1f));
            Assert.That(Vector2.Dot((Vector2)mount.right, Vector2.up), Is.GreaterThan(.99f));
            Assert.That(Vector2.Dot(((Vector2)mount.position - (Vector2)station.Owner.Transform.position).normalized, Vector2.up), Is.GreaterThan(.99f), "Starter GUN must be on the cursor-facing side of the hero.");
            VerifyDirectedRewardsAndHud();
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            var constructor = Object.FindFirstObjectByType<TelekineticConstructorPanel>();
            Assert.That(constructor, Is.Not.Null);
            var rotateButton = (UnityEngine.UI.Button)typeof(TelekineticConstructorPanel).GetField("rotate", Hidden).GetValue(constructor);
            Assert.That(rotateButton.gameObject.activeSelf, Is.False, "F auto-rotation must not be offered.");
            var sizeLabel = (TMPro.TMP_Text)typeof(TelekineticConstructorPanel).GetField("size", Hidden).GetValue(constructor);
            Assert.That(sizeLabel.gameObject.activeSelf, Is.False, "Permanent field progress belongs only in bunker upgrades.");
            Assert.That(constructor.GetComponentsInChildren<Transform>(false).Any(t => t.name == "Controls"), Is.False);
            var stock = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/Constructor/PF_StockItem.prefab");
            Assert.That(stock.GetComponent<UnityEngine.UI.Image>().sprite, Is.Not.Null, "Stock rows share an authored frame.");
            ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/RouteUx/constructor.png"); yield return null;

            aim.SetValue(station, (Vector2)station.Owner.Transform.position + Vector2.left * 10);
            yield return new WaitForSecondsRealtime(.1f);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, 90)), Is.LessThan(1f), "Aim must freeze while editing.");
            station.Interaction.CloseConstructor();
            yield return null;
            yield return null;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(rig.Angle, 180)), Is.LessThan(1f));
            Assert.That(Vector2.Dot((Vector2)mount.right, Vector2.left), Is.GreaterThan(.99f));
            var diagonal = new Vector2(-1, -1).normalized;
            aim.SetValue(station, (Vector2)station.Owner.Transform.position + diagonal * 10);
            yield return null;
            yield return null;
            Assert.That(Vector2.Dot(((Vector2)mount.position - (Vector2)station.Owner.Transform.position).normalized, diagonal), Is.GreaterThan(.99f));
            yield return VerifyDirectedProjectile(station, gun, diagonal);
        }
        finally { aim.SetValue(station, null); }
    }

    // Same production first fight for each authored character, with a clean test profile.
    [UnityTest, Timeout(180000)] public IEnumerator DirectedFirstFightForEveryHero()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        yield return CheckHeroFirstFights();
    }

    private static IEnumerator CheckHeroFirstFights()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true }
            && !SceneTransitionOverlay.IsTransitioning);
        float baselineReach = 0;
        foreach (var assetName in new[] { "01_Gera", "02_Di-mag", "03_Vika" })
        {
            var character = UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/" + assetName + ".asset");
            RunSelectionManager.Instance.SelectCharacter(character);
            yield return null;
            var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
            starter.StartRun(starter.transform);
            yield return CoreTestSupport.Await(() => TutorialController.Active?.Player != null && !SceneTransitionOverlay.IsTransitioning);
            var controller = TutorialController.Active;
            var player = controller.Player;
            var station = controller.Station;
            var movement = player.GetComponent<CharacterMovement2D>();
            var health = player.GetComponent<PlayerHealth>();
            var shift = station.GetComponent<OrbitalCenterShift>();
            Assert.That(Object.FindFirstObjectByType<CharacterSpawner>().SpawnedCharacterData, Is.SameAs(character));
            Assert.That(health.MaxHealth, Is.EqualTo(character.maxHealth));
            Assert.That(movement.speed, Is.EqualTo(character.moveSpeed).Within(.001f));
            Assert.That(station.Rig.Build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
            if (character.Id == CharacterId.Gera) baselineReach = shift.MaximumOffset;
            Assert.That(shift.MaximumOffset, Is.EqualTo(baselineReach * character.centerRangeMultiplier).Within(.001f));
            station.TestRigAimWorld = (Vector2)player.transform.position + Vector2.up * 10f;
            yield return null;
            yield return null;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(station.Rig.Angle, 90)), Is.LessThan(1f));
            movement.MovementIntent = () => Vector2.right;
            yield return CoreTestSupport.Await(() => controller.Step == TutorialStep.FirstEnemies);
            movement.MovementIntent = () => Vector2.zero;
            float started = Time.realtimeSinceStartup;
            while (controller.Step == TutorialStep.FirstEnemies && Time.realtimeSinceStartup - started < 20f)
            {
                var target = EnemyHealth.ActiveInstances.Where(e => e != null)
                    .OrderBy(e => (e.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
                if (target != null) station.TestRigAimWorld = target.transform.position;
                yield return null;
            }
            Assert.That(controller.Step, Is.GreaterThan(TutorialStep.FirstEnemies), character.Id + " must beat the first enemy through real automatic fire.");
            Debug.Log($"[DirectedHero] {character.Id}: HP={health.MaxHealth}, speed={movement.speed}, reach={shift.MaximumOffset}, first enemy defeated");
            station.TestRigAimWorld = null;
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
                Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        }
    }

    [UnityTest, Timeout(150000)] public IEnumerator DirectedHeroStylesInMvp()
    {
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        yield return ExerciseHeroStyles();
    }

    // Measure only the steady-state refresh. Constructing the delegate and
    // switching labels are outside the measured region.
    private static void CheckSteadyVitals(OrbitalStationRuntime station)
    {
        var hud = typeof(HUDManager).GetField("combatVitals", Hidden).GetValue(HUDManager.Instance);
        var method = hud.GetType().GetMethod("Refresh", Hidden);
        var refresh = (System.Action<OrbitalStationRuntime, OrbitalRelayEvent, bool>)
            method.CreateDelegate(typeof(System.Action<OrbitalStationRuntime, OrbitalRelayEvent, bool>), hud);
        for (int i = 0; i < 8; i++) refresh(station, null, false);
        using var recorder = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC.Alloc", 4096,
            Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread | Unity.Profiling.ProfilerRecorderOptions.WrapAroundWhenCapacityReached);
        Assert.That(recorder.Valid, Is.True);
        var allocation = new byte[128];
        System.GC.KeepAlive(allocation);
        Assert.That(recorder.Count, Is.Positive, "The allocation recorder must detect the control array.");
        recorder.Reset();
        recorder.Start();
        for (int i = 0; i < 256; i++) refresh(station, null, false);
        recorder.Stop();
        long recordedBytes = 0;
        for (int i = 0; i < recorder.Count; i++) recordedBytes += recorder.GetSample(i).Value;
        Debug.Log($"[Hud42] tempo refreshes=256 profiler={recordedBytes} samples={recorder.Count}");
        Assert.That(recordedBytes, Is.LessThanOrEqualTo(512), "Stable movement tempo must not allocate every frame.");
    }

    private static IEnumerator ExerciseHeroStyles()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        foreach (var assetName in new[] { "01_Gera", "02_Di-mag", "03_Vika" })
        {
            var character = UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/" + assetName + ".asset");
            RunSelectionManager.Instance.SelectCharacter(character);
            yield return null;
            var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
            starter.StartRun(starter.transform);
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP" &&
                ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
            yield return CoreTestSupport.SelectInitialRouteNode();
            yield return null;
            var player = Object.FindFirstObjectByType<CharacterSpawner>();
            var station = player.Station;
            var rig = station.Rig;
            var gun = rig.Build.Items.Single();
            var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            foreach (var enemy in EnemyHealth.ActiveInstances.ToArray())
                if (enemy != null) Object.Destroy(enemy.gameObject);
            WorldRuleController.Instance?.Clear();
            player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            float expectedRate = character.Id == CharacterId.Gera ? 1.2f : 1f;
            float baseRate = rig.RateFactor(gun);
            Assert.That(baseRate, Is.EqualTo(1f).Within(.001f));
            var originalCapture = Time.captureFramerate;
            Time.captureFramerate = 0;
            try
            {
                MoveToNeutral(station);
                var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
                var center = GameplayAreaService.Instance.PlayableArea.bounds.center;
                body.position = center;
                body.transform.position = center;
                Physics2D.SyncTransforms();
                float travelled = 0f;
                movement.Travelled += distance => travelled += distance;
                float started = Time.time;
                movement.MovementIntent = () =>
                {
                    float angle = (Time.time - started) * 2f;
                    return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                };
                float end = Time.realtimeSinceStartup + 10f;
                while (Time.time - started < 3f && Time.realtimeSinceStartup < end) yield return null;
                Debug.Log($"[HeroPhysics] {character.Id}: pos={body.position}, simulated={body.simulated}, constraints={body.constraints}, bodyType={body.bodyType}, enabled={movement.enabled}, speed={movement.WalkingSpeed}, acceleration={movement.WalkingAcceleration}, fixed={Time.fixedDeltaTime}, scale={Time.timeScale}, mode={Physics2D.simulationMode}, dt={Time.time-started}");
                Debug.Log($"[HeroStyleMovement] {character.Id}: travelled={travelled}, measured={movement.MeasuredMovementSpeed}, input={movement.HasMovementInput}");
                Assert.That(travelled, Is.GreaterThan(4f), "Fixture must actually move in the arena, not push against a wall.");
                Assert.That(rig.RateFactor(gun), Is.EqualTo(expectedRate).Within(.02f), character.Id + " movement must affect actual weapon rate only as designed.");
                yield return null;
                var tempoHud = GameObject.Find("Movement tempo");
                if (character.Id == CharacterId.Gera)
                {
                    Assert.That(tempoHud, Is.Not.Null, "Gera needs visible feedback for the actual movement rate bonus.");
                    Assert.That(tempoHud.GetComponentInChildren<TMPro.TMP_Text>().text, Does.Contain("+20%"));
                    CheckSteadyVitals(station);
                    yield return Capture("hero-tempo-hud");
                }
                else Assert.That(tempoHud, Is.Null, "Do not add Gera's stat to other heroes.");
                Assert.That(GameObject.Find("Rotation energy"), Is.Null, "Directed heroes have no rotation energy.");
                Assert.That(station.Interaction.OpenConstructor(), Is.True);
                rig.Build.Grant(TelekineticPart.FR);
                Assert.That(rig.Place(TelekineticPart.FR, gun.Position + Vector2Int.up), Is.True);
                Assert.That(rig.RateFactor(gun), Is.EqualTo(expectedRate * rig.Modules.RapidMultiplier).Within(.03f));
                float pauseUntil = Time.realtimeSinceStartup + .15f;
                while (Time.realtimeSinceStartup < pauseUntil) yield return null;
                Assert.That(rig.RateFactor(gun), Is.EqualTo(expectedRate * rig.Modules.RapidMultiplier).Within(.03f), "Pause must freeze the accumulated tempo.");
                movement.MovementIntent = () => Vector2.zero;
                station.Interaction.CloseConstructor();
                float stopped = Time.time;
                float stopDeadline = Time.realtimeSinceStartup + 5f;
                while (Time.time - stopped < 1.3f && Time.realtimeSinceStartup < stopDeadline) yield return null;
                Assert.That(rig.RateFactor(gun), Is.EqualTo(rig.Modules.RapidMultiplier).Within(.02f), "Stopping must remove tempo but keep FR.");
                if (character.Id == CharacterId.Gera)
                    Assert.That(tempoHud.GetComponentInChildren<TMPro.TMP_Text>().text, Does.Contain("+0%"));
                station.BulletTime.Reset();
                station.BulletTime.Tick(true, 3f);
                Assert.That(station.BulletTime.Energy, Is.EqualTo(character.Id == CharacterId.DiMag ? 1f / 3f : 0f).Within(.001f));
                station.BulletTime.Tick(true, 1.5f);
                Assert.That(station.BulletTime.Energy, Is.Zero.Within(.001f));
                station.BulletTime.Reset();
                Assert.That(station.BulletTime.Energy, Is.EqualTo(1f));
                Debug.Log($"[HeroStyle] {character.Id}: rate={expectedRate}, Shift capacity verified, FR preserved");
            }
            finally
            {
                Time.captureFramerate = originalCapture;
                movement.MovementIntent = null;
                station.BulletTime.Reset();
            }
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
                Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        }
    }

    // Create the closure after EnterPlayMode: domain reload cannot retain
    // a compiler-generated display class allocated before EnterPlayMode.
    private static IEnumerator VerifyDirectedProjectile(OrbitalStationRuntime station, TelekineticItem gun, Vector2 diagonal)
    {
        var combat = (ProductionOrbitalCombatAdapter)station.Combat;
        Vector2? flight = null;
        void Capture(long id, int weapon, Vector2 direction) { if (weapon == gun.Id) flight = direction; }
        combat.ProjectileSpawned += Capture;
        try
        {
            gun.ShotRemaining = 0;
            yield return CoreTestSupport.Await(() => flight.HasValue);
            Assert.That(Vector2.Dot(flight.Value, diagonal), Is.GreaterThan(.99f), "Actual projectile must fly toward the cursor.");
        }
        finally { combat.ProjectileSpawned -= Capture; }
    }

    private static void VerifyDirectedRewardsAndHud()
    {
        var kinds = UpgradeManager.Instance.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Select(reward => reward.RewardKind).ToArray();
        CollectionAssert.Contains(kinds, OrbitalRewardKind.Pistol);
        if (OrbitalRewardProvider.IsModuleUnlocked(OrbitalModuleKind.Shotgun))
            CollectionAssert.Contains(kinds, OrbitalRewardKind.Shotgun);
        else CollectionAssert.DoesNotContain(kinds, OrbitalRewardKind.Shotgun);
        CollectionAssert.Contains(kinds, OrbitalRewardKind.Sniper);
        CollectionAssert.DoesNotContain(kinds, OrbitalRewardKind.Saw);
        CollectionAssert.DoesNotContain(kinds, OrbitalRewardKind.ContactDamage);
        CollectionAssert.DoesNotContain(kinds, OrbitalRewardKind.ContactSize);
        Assert.That(GameObject.Find("Rotation energy"), Is.Null, "Obsolete rotation energy is not a gameplay stat.");
    }

    [Test] public void PermanentFieldRules()
    {
        string mask = PermanentGridProgression.DefaultMask;
        Assert.That(mask.Length, Is.EqualTo(81));
        Assert.That(PermanentGridProgression.UnlockedCount(mask), Is.EqualTo(8));
        Assert.That(PermanentGridProgression.CanUnlock(mask, Vector2Int.zero), Is.False);
        Assert.That(PermanentGridProgression.CanUnlock(mask, new Vector2Int(2, 2)), Is.False, "Diagonal-only contact is insufficient.");
        Assert.That(PermanentGridProgression.CanUnlock(mask, new Vector2Int(5, 0)), Is.False);
        Assert.That(PermanentGridProgression.TryUnlock(mask, new Vector2Int(2, 0), out string larger), Is.True);
        Assert.That(PermanentGridProgression.UnlockedCount(larger), Is.EqualTo(9));

        var build = new TelekineticBuild();
        Assert.That(build.TrySetPermanentField(mask), Is.True);
        Assert.That(build.ValidateInventory(), Is.True);
        Assert.That(build.Place(TelekineticPart.Pistol, Vector2Int.right), Is.True);
        Assert.That(build.Place(TelekineticPart.FR, new Vector2Int(2, 0)), Is.False);
        Assert.That(build.TrySetPermanentField(larger), Is.False, "A run snapshot cannot change.");
        Assert.That(build.Expand(), Is.False);
        Assert.That(build.CanMove(build.Items[0], new Vector2Int(2, 0), 0), Is.False);
        var reloaded = JsonUtility.FromJson<TelekineticBuild>(JsonUtility.ToJson(build));
        Assert.That(reloaded.PermanentField, Is.EqualTo(mask));
        Assert.That(reloaded.ValidateInventory(), Is.True);
        Assert.That(reloaded.Place(TelekineticPart.FR, new Vector2Int(2, 0)), Is.False);

        var next = new TelekineticBuild();
        Assert.That(next.TrySetPermanentField(larger), Is.True);
        Assert.That(next.Place(TelekineticPart.Pistol, Vector2Int.right), Is.True);
        Assert.That(next.Place(TelekineticPart.FR, new Vector2Int(2, 0)), Is.True);
        Assert.That(next.Place(TelekineticPart.Shotgun, new Vector2Int(1, 1)), Is.False, "Whole footprint must fit.");

        // Test the same wallet/save boundary used by bunker purchases, in an isolated profile.
        bool ownSandbox = !PlayerPrefs.IsSandboxActive;
        if (ownSandbox) PlayerPrefs.BeginSandbox(true);
        var fixture = new GameObject("Permanent grid wallet test");
        try
        {
            Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
            Assert.That(CurrencyManager.Instance == null, Is.True);
            PlayerPrefs.SetInt("TOTAL_GOLD", 100);
            PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
            var wallet = fixture.AddComponent<CurrencyManager>();
            wallet.AddGoldExact(100 - wallet.TotalGold);
            Assert.That(wallet.TotalGold, Is.EqualTo(100));
            Assert.That(PermanentGridProgression.TryPurchase(wallet, new Vector2Int(2, 0), 60), Is.True);
            Assert.That(wallet.TotalGold, Is.EqualTo(40));
            Assert.That(PermanentGridProgression.ReadMask(), Is.EqualTo(larger));
            Assert.That(PermanentGridProgression.TryPurchase(wallet, new Vector2Int(2, 0), 30), Is.False);
            Assert.That(PermanentGridProgression.TryPurchase(wallet, new Vector2Int(3, 0), 60), Is.False);
            Assert.That(wallet.TotalGold, Is.EqualTo(40));
            Assert.That(PermanentGridProgression.ReadMask(), Is.EqualTo(larger));
            Assert.That(build.PermanentField, Is.EqualTo(mask));
        }
        finally
        {
            Object.DestroyImmediate(fixture);
            if (ownSandbox) PlayerPrefs.EndSandbox();
        }
    }


    [UnityTest, Timeout(90000)] public IEnumerator PermanentGridInUpgradeStation()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        PlayerPrefs.DeleteKey("ORBITAL_SLOT_PENDING");
        var currency = CurrencyManager.Instance;
        currency.AddGoldExact(100 - currency.TotalGold);
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        panels.OpenUpgrade();
        yield return null;
        var card = GameObject.Find("SelectionCard_directed-grid");
        Assert.That(card, Is.Not.Null, "Grid must be the first upgrade entry.");
        Assert.That(VisibleUpgradeCard(card.transform.parent, 0), Is.SameAs(card));
        card.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        yield return null;
        var cell = GameObject.Find("GridCell_2_0");
        Assert.That(cell, Is.Not.Null);
        var select = cell.GetComponent<UnityEngine.UI.Button>();
        Assert.That(select.interactable, Is.True);
        var other = GameObject.Find("GridCell_0_2").GetComponent<UnityEngine.UI.Button>();
        var locked = GameObject.Find("GridCell_4_4").GetComponent<UnityEngine.UI.Button>();
        Assert.That(other.interactable, Is.True);
        Assert.That(locked.interactable, Is.False);
        var buy = GameObject.Find("PurchaseGridCell").GetComponent<UnityEngine.UI.Button>();
        Assert.That(buy.interactable, Is.False);
        var status = GameObject.Find("GridStatus").GetComponent<TMPro.TextMeshProUGUI>();
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        var atRest = select.targetGraphic.color;
        var otherAtRest = other.targetGraphic.color;
        UnityEngine.EventSystems.ExecuteEvents.Execute(cell, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerEnterHandler);
        Assert.That(select.targetGraphic.color, Is.Not.EqualTo(atRest), "Hover must highlight the intended frontier cell.");
        Assert.That(other.targetGraphic.color, Is.EqualTo(otherAtRest), "Hover must not light unrelated cells.");
        Assert.That(status.text, Does.Contain("9/80").And.Contain("50"), "Preview the result and cost before a click.");
        Assert.That(buy.interactable, Is.False, "Hover does not select or buy.");
        Assert.That(currency.TotalGold, Is.EqualTo(100));
        yield return Capture("bunker-grid-hover");
        UnityEngine.EventSystems.ExecuteEvents.Execute(cell, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerExitHandler);
        Assert.That(select.targetGraphic.color, Is.EqualTo(atRest));
        select.onClick.Invoke();
        Assert.That(buy.interactable, Is.True);
        Assert.That(currency.TotalGold, Is.EqualTo(100), "Selection does not spend gold.");
        yield return Capture("bunker-permanent-grid");
        buy.onClick.Invoke();
        yield return null;
        Assert.That(currency.TotalGold, Is.EqualTo(50));
        Assert.That(PermanentGridProgression.UnlockedCount(PermanentGridProgression.ReadMask()), Is.EqualTo(9));
        Assert.That(select.interactable, Is.False, "Owned cells are not selectable.");
        currency.AddGoldExact(-50);
        other.onClick.Invoke();
        Assert.That(buy.interactable, Is.False, "Insufficient gold must visibly disable purchase.");
        Assert.That(status.text, Does.Contain("50"));
        yield return Capture("bunker-grid-unaffordable");
        currency.AddGoldExact(50);
        Assert.That(card.transform.parent.childCount, Is.GreaterThan(1), "Other upgrades must still be listed.");
        var next = VisibleUpgradeCard(card.transform.parent, 1).GetComponent<UnityEngine.UI.Button>();
        next.onClick.Invoke();
        yield return null;
        Assert.That(GameObject.Find("PurchaseGridCell"), Is.Null, "Ordinary upgrade restores its existing detail view.");        panels.CloseAll(false);
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        var build = player.Station.Rig.Build;
        Assert.That(build.HasPermanentField, Is.True);
        Assert.That(PermanentGridProgression.UnlockedCount(build.PermanentField), Is.EqualTo(9));
        Assert.That(build.IsUnlockedCell(new Vector2Int(2, 0)), Is.True);
        Assert.That(build.IsUnlockedCell(new Vector2Int(2, 1)), Is.False);
        Assert.That(build.Expand(), Is.False);
        Assert.That(build.CanFitFootprint(TelekineticPart.Chain), Is.False);
        VerifyDirectedRewardsAndHud();
        Assert.That(player.Station.Interaction.OpenConstructor(), Is.True);
        yield return Capture("run-permanent-grid");
        var constructor = Object.FindFirstObjectByType<TelekineticConstructorPanel>();
        var label = (TMPro.TMP_Text)typeof(TelekineticConstructorPanel).GetField("size", Hidden).GetValue(constructor);
        var loc = LocalizationService.Instance;
        var originalLanguage = loc.CurrentLanguage;
        foreach (var language in new[] { GameLanguage.English, GameLanguage.Russian })
        {
            loc.SetLanguage(language);
            yield return Capture("run-grid-" + language);
            Assert.That(label.text, Is.EqualTo(string.Format(loc.Get("bunker.grid.count"), 9, 80)),
                "Open constructor must update the cell counter without closing/reopening.");
        }
        loc.SetLanguage(originalLanguage);
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator DirectedRelayInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckDirectedRelay);
    }

    private static IEnumerator CheckDirectedRelay(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        Assert.That(rig.Build.Items.Count, Is.EqualTo(1));
        Assert.That(rig.Build.Items[0].Kind, Is.EqualTo(TelekineticPart.Pistol));
        WorldRuleController.Instance?.Clear();
        foreach (var enemy in EnemyHealth.ActiveInstances.ToArray())
            if (enemy != null) Object.Destroy(enemy.gameObject);
        var spawner = Object.FindFirstObjectByType<WorldEventSpawner>();
        spawner.ClearAllDebugEvents();
        yield return null;
        var prefab = spawner.EventPrefabs.OfType<OrbitalRelayEvent>().FirstOrDefault(spawner.IsEventPrefabEnabled);
        Assert.That(prefab, Is.Not.Null);
        var bounds = GameplayAreaService.Instance.PlayableArea.bounds;
        WorldEvent spawned = null;
        foreach (float y in new[] { .5f, .3f, .7f })
        {
            foreach (float x in new[] { .5f, .3f, .7f })
            {
                var point = new Vector2(Mathf.Lerp(bounds.min.x, bounds.max.x, x),
                    Mathf.Lerp(bounds.min.y, bounds.max.y, y));
                if (spawner.SpawnSiteEventAt(prefab, point, bounds.center, bounds.size, false, out spawned))
                    break;
            }
            if (spawned != null) break;
        }
        var relay = spawned as OrbitalRelayEvent;
        Assert.That(relay, Is.Not.Null, "An authored production Relay must fit the arena.");
        var start = (CircleCollider2D)typeof(OrbitalRelayEvent).GetField("startArea", Hidden).GetValue(relay);
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        body.position = start.transform.TransformPoint(start.offset);
        body.transform.position = body.position;
        body.linearVelocity = Vector2.zero;
        Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(() => relay.CanInteract);

        var wallet = CurrencyManager.Instance;
        var manager = UpgradeManager.Instance;
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        var oldIntent = movement.MovementIntent;
        var mask = rig.Build.PermanentField;
        var phases = new System.Collections.Generic.HashSet<OrbitalRelayPhase>();
        int activations = 0, goldBeforeResult = 0, commits = 0;
        OrbitalRelayResult? result = null;
        relay.PhaseChanged += phase => phases.Add(phase);
        relay.Finished += value => { result = value; goldBeforeResult = wallet.TotalGold; activations = relay.Snapshot.StabilizationActivations; };
        manager.RewardCommitted += _ => commits++;
        Time.captureFramerate = 30;
        movement.MovementIntent = () => relay != null && !relay.IsCompleted
            ? OrbitalRelayBotSteering.GetDesiredMovement(relay, station, body.position) : Vector2.zero;
        try
        {
            relay.Interact();
            Assert.That(relay.IsStarted, Is.True);
            float deadline = Time.realtimeSinceStartup + 75f;
            while (!result.HasValue && Time.realtimeSinceStartup < deadline)
            {
                if (relay != null && relay.ActiveNode != null)
                    station.TestRigAimWorld = relay.ActiveNode.transform.position;
                yield return null;
            }
            Assert.That(result.HasValue, Is.True, "Relay must complete within its active runtime.");
            Assert.That(result.Value.Success, Is.True, "Actual mouse-directed weapon contact must stabilize all nodes.");
            Assert.That(activations, Is.EqualTo(3));
            Assert.That(phases.Contains(OrbitalRelayPhase.Transition), Is.True);
            Assert.That(phases.Contains(OrbitalRelayPhase.Bonus), Is.True);
            Assert.That(result.Value.BonusActivations, Is.GreaterThan(0));
            Assert.That(wallet.TotalGold, Is.EqualTo(goldBeforeResult + result.Value.Gold));
            Assert.That(result.Value.UpgradeSelections, Is.EqualTo(1));
            movement.MovementIntent = () => Vector2.zero;
            yield return CoreTestSupport.Await(() => manager.IsChoosingUpgrade);
            var levels = rig.Build.Items.Concat(rig.Build.Reserve).ToDictionary(item => item.Id, item => item.Level);
            var cards = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
            int index = System.Array.FindIndex(cards, card => OrbitalRewardProvider.GetRigPart(card.RewardKind).HasValue);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            var promised = OrbitalRewardProvider.GetRigPart(cards[index].RewardKind).Value;
            yield return ClickReward(index);
            Assert.That(commits, Is.EqualTo(1));
            AssertNewPart(rig.Build, levels, promised);
            Assert.That(rig.Build.PermanentField, Is.EqualTo(mask));
            Assert.That(manager.IsRewardQueueIdle, Is.True);
            Assert.That(station.InputOwner.IsConstructing, Is.False);
        }
        finally
        {
            movement.MovementIntent = oldIntent;
            station.TestRigAimWorld = null;
        }
    }

    private static GameObject VisibleUpgradeCard(Transform cards, int index)
    {
        for (int i = 0; i < cards.childCount; i++)
        {
            var child = cards.GetChild(i).gameObject;
            if (!child.activeInHierarchy || child.GetComponent<BunkerSelectionCardView>() == null) continue;
            if (index-- == 0) return child;
        }
        return null;
    }
}
#endif
