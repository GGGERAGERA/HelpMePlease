#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class Workshop42BunkerTests
{
    private const string Scenes = "Assets/_Project/Scenes/MainBuild/";
    private const string ScenePath = Scenes + "MainMenu.unity";
    private const string Surface = Scenes + "MVP.unity";
    private const string Previous = "Workshop42BunkerTests.Previous";
    private const string Output = "Artifacts/GeneratedQA/Workshop42Production/Walk/";
    private CharacterMovement2D player;
    private BunkerCursorInteractor cursor;
    private BunkerPanelManager panels;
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
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Tour();
    }

    private static void StartIn(string path)
    {
        // Seed the isolated profile before entering Play Mode so all three normal entry points
        // read it through the same production composition as a player.
        Assert.That(PlayerPrefs.IsSandboxActive, Is.False);
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        PlayerPrefs.SetInt("TOTAL_GOLD", 1500);
        PlayerPrefs.SetInt(CurrencyManager.CoresKey, 25);
        SessionState.SetString(Previous, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
        Directory.CreateDirectory(Output);
        BunkerDebugTools.SetGameView1600();
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator LaunchAndReturn()
    {
        const string title = Scenes + "StartScreen.unity";
        StartIn(title);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.Await(() => Ready(title));
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        var menu = Object.FindFirstObjectByType<StartScreenController>();
        yield return Capture("Title");
        Click(Reference<Button>(menu, "settingsButton"));
        yield return CheckSettings(Reference<AudioSettingsPanel>(menu, "settings"), "TitleSettings");
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(Reference<Button>(menu, "settingsButton").gameObject));
        Click(Reference<Button>(menu, "beginButton"));
        yield return Depart();
        yield return ReturnThroughPause();
        yield return UnloadHoveredStation();
    }

    private static IEnumerator UnloadHoveredStation()
    {
        // Force the teardown order where the lift disappears before the cursor.
        var pointer = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        var arrow = LaunchStation();
        pointer.UpdateHoverAt(arrow.ClickPosition);
        Assert.That(arrow.IsHovered, Is.True);
        Object.Destroy(arrow.gameObject);
        yield return null;
        Assert.That(arrow == null, Is.True);
        pointer.enabled = false;
    }

    [UnityTest, Timeout(150000)]
    public IEnumerator CombatInterface()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return CheckCombatInterface();
    }

    private static IEnumerator CheckCombatInterface()
    {
        var hud = HUDManager.Instance;
        var flow = RunFlowController.Instance;
        var spawner = Object.FindFirstObjectByType<CharacterSpawner>();
        var health = spawner.SpawnedPlayer.GetComponent<PlayerHealth>();
        var xp = ExperienceManager.Instance;
        var hpBar = Reference<Slider>(hud, "healthSlider");
        var xpBar = Reference<Slider>(hud, "experienceSlider");
        var timer = Reference<TMPro.TMP_Text>(hud, "timerText");
        var route = Reference<RunRouteProgressView>(hud, "routeProgressView");
        var objective = Reference<TMPro.TMP_Text>(route, "objectiveText");
        var pressure = Reference<RunPressureMeter>(hud, "pressureMeter");
        var tab = Reference<ConstructorHudHint>(hud, "constructorHint").GetComponent<Button>();
        var map = Reference<TacticalMapHUD>(hud, "tacticalMap");
        var marker = Reference<TacticalMapMarker>(map, "exitMarker");
        Image barrier;
        using (var data = new SerializedObject(map))
            barrier = (Image)data.FindProperty("exitDoorway").GetArrayElementAtIndex(3).objectReferenceValue;
        yield return CoreTestSupport.Await(() => hud.IsPlayerBound && hud.IsInformationVisible && tab.IsInteractable());
        yield return CoreTestSupport.Await(() => marker.Rect.gameObject.activeInHierarchy);
        Assert.That(barrier.isActiveAndEnabled && !flow.IsExitUnlocked, Is.True);
        yield return Capture("HudStart");
        string initialClock = timer.GetParsedText();
        float hpBefore = health.CurrentHealth;
        int xpBefore = xp.CurrentExp;
        Assert.That(health.TakeDamage(health.MaxHealth * .25f, Vector2.zero), Is.True);
        health.DebugInvulnerable = true;
        xp.AddExperience(3);
        xp.AddXpGainPercent(-1f);
        yield return Capture("HudHit");
        Assert.That(health.CurrentHealth, Is.LessThan(hpBefore));
        Assert.That(hpBar.normalizedValue, Is.EqualTo(health.CurrentHealth / health.MaxHealth).Within(.001f));
        Assert.That(xp.CurrentExp, Is.GreaterThan(xpBefore));
        Assert.That(xpBar.normalizedValue, Is.EqualTo((float)xp.CurrentExp / xp.ExpToNextLevel).Within(.001f));
        foreach (var rect in new[] { hpBar.fillRect, xpBar.fillRect, timer.rectTransform, (RectTransform)tab.transform,
                     (RectTransform)pressure.transform, Reference<RectTransform>(map, "mapFrame"), marker.Rect })
        {
            Assert.That(rect.gameObject.activeInHierarchy && rect.rect.width > 0f && rect.rect.height > 0f, Is.True, rect.name);
            var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                Assert.That(point.x, Is.InRange(-1f, Screen.width + 1f), rect.name);
                Assert.That(point.y, Is.InRange(-1f, Screen.height + 1f), rect.name);
            }
        }
        hud.SetTacticalMapVisible(false);
        Assert.That(map.LayoutRoot.gameObject.activeInHierarchy, Is.False);
        hud.SetTacticalMapVisible(true);
        Assert.That(map.LayoutRoot.gameObject.activeInHierarchy, Is.True);
        Click(tab);
        yield return Frames(3);
        Assert.That(Time.timeScale, Is.Zero);
        Assert.That(spawner.Station.Rig.Editing && !hud.IsInformationVisible, Is.True);
        Assert.That(spawner.Station.InputOwner.TryToggleConstructor(), Is.True);
        yield return CoreTestSupport.Await(() => hud.IsInformationVisible && tab.IsInteractable());
        yield return CoreTestSupport.Await(() => timer.GetParsedText() != initialClock);
        Assert.That(pressure.Value, Is.GreaterThan(0f));
        Assert.That(pressure.Value, Is.EqualTo(RunStateManager.Instance.ThreatValue).Within(.001f));
        yield return Capture("HudLater");
        yield return CoreTestSupport.Await(() => flow.SectorElapsedTime >= 7f);
        yield return Capture("HudCombat");
        yield return CheckMarkerClearance(hud, health.transform.position, route, map);
        var readout = Reference<OrbitalRelayHud>(hud, "relayReadout");
        Assert.That(readout.gameObject.activeSelf, Is.False);
        var events = Object.FindFirstObjectByType<WorldEventSpawner>();
        var prefab = AssetDatabase.LoadAssetAtPath<OrbitalRelayEvent>(OrbitalRelayAuthoring.PrefabPath);
        // Free one site slot for a deterministic Relay, regardless of the sector's event roll.
        ProductionAnomalySite.ActiveSites.First(site => !site.IsSpecial).ClearObjectiveForDebug();
        Assert.That(events.SpawnDebugEventAt(prefab, health.transform.position, false, out var relay), Is.True);
        yield return CoreTestSupport.Await(() => relay.CanInteract);
        relay.Interact();
        yield return CoreTestSupport.Await(() => readout.gameObject.activeInHierarchy);
        yield return new WaitForSecondsRealtime(.35f);
        Assert.That(Object.FindObjectsByType<OrbitalRelayHud>(FindObjectsSortMode.None), Is.EqualTo(new[] { readout }));
        Assert.That(Reference<TMPro.TMP_Text>(readout, "activationsValue").text, Is.EqualTo("0 / 3"));
        Assert.That(Reference<RectTransform>(Reference<Component>(hud, "combatVitals"), "relayRow").gameObject.activeSelf, Is.False);
        yield return Capture("HudRelay");
        relay.Cancel();
        yield return CoreTestSupport.Await(() => !readout.gameObject.activeSelf);
        yield return CoreTestSupport.Await(() => !RunMessageService.Instance.View.IsPanelVisible);
        typeof(RunFlowController).GetProperty(nameof(RunFlowController.SectorElapsedTime))
            .SetValue(flow, RunStateManager.Instance.CurrentSector.Duration);
        yield return CoreTestSupport.Await(() => flow.IsExitUnlocked && !barrier.enabled);
        yield return new WaitForSecondsRealtime(.18f);
        yield return Capture("HudExit");
        var notice = RunMessageService.Instance.View;
        Assert.That(notice.IsPanelVisible, Is.True);
        Assert.That(((RectTransform)notice.transform).rect.height, Is.LessThan(60f));
        Assert.That(timer.GetParsedText(), Is.EqualTo("0:00"));
        Assert.That(objective.text, Is.EqualTo(LocalizationService.Instance.Get("hud.objective.exit")));
        Assert.That(marker.Rect.gameObject.activeInHierarchy, Is.True);
        Assert.That(flow.IsLevelCompleted, Is.False);
        Assert.That(ProductionSectorExit.ActiveExits.Single().IsAvailable, Is.True);
        health.DebugInvulnerable = false;
        Assert.That(health.TakeDamage(health.MaxHealth * 10, Vector2.zero), Is.True);
        yield return CoreTestSupport.Await(() => health.IsDead && Time.timeScale == 0f);
        var death = Object.FindFirstObjectByType<DeathResultPresentation>();
        Assert.That(death, Is.Not.Null);
        var resultGroup = death.GetComponent<CanvasGroup>();
        yield return CoreTestSupport.Await(() => resultGroup.alpha >= 1f && Reference<RectTransform>(death, "window").gameObject.activeInHierarchy);
        yield return Capture("Defeat");
        PointAt(Reference<Button>(death, "restartButton"));
        Click(Reference<Button>(death, "bunkerButton"));
        yield return CoreTestSupport.Await(() => Ready(ScenePath));
        Assert.That(PlayerPrefs.IsSandboxActive && RunStateManager.Instance.IsRunEnded, Is.True);
        yield return new WaitForSecondsRealtime(.65f);
        yield return Capture("DefeatReturn");
    }

    private static IEnumerator CheckMarkerClearance(HUDManager hud, Vector3 origin,
        RunRouteProgressView route, TacticalMapHUD map)
    {
        var target = new GameObject("HUD marker test").transform;
        var marker = hud.CreateWorldEventMarker(target, "event.relay.marker");
        var arrow = Reference<RectTransform>(marker, "arrowTransform");
        var label = Reference<TMPro.TMP_Text>(marker, "labelText").rectTransform;
        var reward = (RectTransform)Reference<TMPro.TMP_Text>(route, "rewardText").transform.parent;
        var controls = Reference<BulletTimeHudView>(hud, "bulletTimeView").rectTransform;
        var tracker = Reference<GameplayTargetTracker>(hud, "targetTracker").LayoutRoot;
        var panelCorners = new Vector3[4];
        var markerCorners = new Vector3[4];
        foreach (var (direction, panel, name) in new[] {
            (Vector3.up, reward, "HudAbove"), (Vector3.down, controls, "HudBelow"),
            (new Vector3(1, 1), map.LayoutRoot, "HudMap"), (new Vector3(-1, -1), tracker, "HudTarget")
        })
        {
            target.position = origin + direction * 80;
            yield return Frames(2);
            Assert.That(marker.isActiveAndEnabled && panel.gameObject.activeInHierarchy, Is.True, name);
            panel.GetWorldCorners(panelCorners);
            if (direction.y > 0)
            {
                arrow.GetWorldCorners(markerCorners);
                Assert.That(markerCorners.Max(p => p.y), Is.LessThan(panelCorners[0].y), name);
            }
            else
            {
                label.GetWorldCorners(markerCorners);
                Assert.That(markerCorners[0].y, Is.GreaterThan(panelCorners[2].y), name);
            }
            yield return Capture(name);
        }
        hud.RemoveWorldEventMarker(marker);
        Object.Destroy(target.gameObject);
    }

    [UnityTest, Timeout(180000)]
    public IEnumerator ConstructorAndReserve()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return CheckConstructor();
    }

    private static IEnumerator CheckConstructor()
    {
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        var rig = station.Rig;
        var build = rig.Build;
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(new Vector2Int(1600, 900)));
        var hint = Object.FindFirstObjectByType<ConstructorHudHint>().GetComponent<Button>();
        Click(hint);
        yield return Frames(4);
        Assert.That(rig.Editing, Is.True);
        Assert.That(Time.timeScale, Is.Zero);
        yield return Capture("RigStart");
        station.Interaction.CloseConstructor();
        var damage = build.Grant(TelekineticPart.DMG);
        var duplicate = build.Grant(TelekineticPart.DMG);
        build.Grant(TelekineticPart.FR);
        build.Grant(TelekineticPart.Shotgun);
        build.Grant(TelekineticPart.Saw);
        build.Grant(TelekineticPart.Sniper);
        build.Grant(TelekineticPart.RIC);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView")).Focus();
        yield return Frames(5);
        yield return Capture("RigStock");
        var panel = Object.FindFirstObjectByType<TelekineticConstructorPanel>();
        Assert.That(panel, Is.Not.Null);
        bool auto = rig.AutoRotate;
        Click(Reference<Button>(panel, "rotate"));
        Assert.That(rig.AutoRotate, Is.Not.EqualTo(auto));
        yield return RigEvent(EventType.KeyDown, Vector2.zero, KeyCode.F);
        Assert.That(rig.AutoRotate, Is.EqualTo(auto));
        var gun = build.Items.First(item => item.IsWeapon);
        float angle = rig.Angle, cooldown = gun.ShotRemaining;
        Vector2 core = new(800, 441), first = new(1367, 210), above = new(800, 337);
        yield return RigEvent(EventType.MouseDown, first);
        yield return RigEvent(EventType.MouseDrag, core);
        yield return Capture("RigInvalid");
        yield return RigEvent(EventType.MouseUp, core);
        Assert.That(build.Reserve, Does.Contain(damage));
        yield return RigEvent(EventType.MouseDown, first);
        yield return RigEvent(EventType.KeyDown, first, KeyCode.R);
        yield return RigEvent(EventType.MouseDrag, above);
        yield return Capture("RigPreview");
        yield return RigEvent(EventType.MouseUp, above);
        Assert.That(build.At(Vector2Int.up), Is.SameAs(damage));
        Assert.That(damage.QuarterTurns, Is.EqualTo(1));
        yield return new WaitForSecondsRealtime(.42f);
        yield return Capture("RigInstalled");
        yield return RigEvent(EventType.KeyDown, above, KeyCode.M);
        yield return Capture("RigMerge");
        yield return RigEvent(EventType.MouseDown, first);
        yield return RigEvent(EventType.MouseUp, first);
        Assert.That(damage.Level, Is.EqualTo(2));
        Assert.That(build.Reserve.Contains(duplicate), Is.False);
        yield return RigEvent(EventType.MouseDown, above);
        yield return RigEvent(EventType.MouseDrag, above + Vector2.left * 104);
        yield return RigEvent(EventType.MouseUp, above + Vector2.left * 104);
        Assert.That(build.At(new Vector2Int(-1, 1)), Is.SameAs(damage));
        yield return Capture("RigMoved");
        var muzzle = core + new Vector2(gun.Position.x, -gun.Position.y) * 104;
        var source = above - Vector2.right * 104;
        var socket = muzzle + Vector2.right * 104;
        float baseDamage = rig.DamageFactor(gun);
        yield return RigEvent(EventType.MouseDown, source);
        yield return RigEvent(EventType.MouseDrag, socket);
        yield return Capture("RigBuffPreview");
        yield return RigEvent(EventType.MouseUp, socket);
        Assert.That(rig.DamageFactor(gun), Is.GreaterThan(baseDamage));
        yield return RigEvent(EventType.MouseDown, muzzle);
        yield return RigEvent(EventType.MouseUp, muzzle);
        yield return new WaitForSecondsRealtime(.42f);
        yield return Capture("RigLinked");
        Assert.That(Reference<TMPro.TextMeshProUGUI>(panel, "linkCount").text, Is.EqualTo("1"));
        Assert.That(Reference<TMPro.TextMeshProUGUI>(panel, "bonus").text, Does.Contain("→"));
        yield return RigEvent(EventType.MouseDown, socket);
        yield return RigEvent(EventType.MouseDrag, first);
        yield return RigEvent(EventType.MouseUp, first);
        Assert.That(build.Reserve, Does.Contain(damage));
        Assert.That(damage.Level, Is.EqualTo(2));
        Assert.That(rig.DamageFactor(gun), Is.EqualTo(baseDamage));
        float heading = gun.Heading;
        yield return RigEvent(EventType.MouseDown, muzzle);
        yield return RigEvent(EventType.MouseUp, muzzle);
        yield return RigEvent(EventType.ScrollWheel, muzzle, delta: Vector2.up);
        Assert.That(Mathf.DeltaAngle(heading, gun.Heading), Is.EqualTo(-45).Within(.01f));
        Assert.That(gun.ShotRemaining, Is.EqualTo(cooldown));
        Assert.That(rig.Angle, Is.EqualTo(angle));
        Assert.That(build.ValidateInventory(), Is.True);
        yield return Capture("RigAimed");
        Click(Reference<Button>(panel, "close"));
        Assert.That(rig.Editing, Is.False);
        foreach (var part in new[] { TelekineticPart.Link, TelekineticPart.Knock, TelekineticPart.Echo,
                     TelekineticPart.Slow, TelekineticPart.Splash, TelekineticPart.Chain })
            build.Grant(part);
        for (int side = 7; side <= 9; side += 2)
        {
            Assert.That(build.Expand(), Is.True);
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            yield return Frames(4);
            yield return Capture("RigArea" + side);
            yield return RigEvent(EventType.ScrollWheel, first, delta: new Vector2(0, 30));
            yield return Capture("RigScroll" + side);
            Assert.That(build.ValidateInventory(), Is.True);
            yield return RigEvent(EventType.ScrollWheel, first, delta: new Vector2(0, -30));
            station.Interaction.CloseConstructor();
        }

        // A newly earned part below the fold must be visible and usable without scrolling.
        var rewards = UpgradeManager.Instance;
        Assert.That(rewards.DebugForceOrbitalReward(OrbitalRewardKind.DamageLink), Is.True);
        var card = Object.FindFirstObjectByType<UpgradeCardView>().GetComponent<Button>();
        yield return CoreTestSupport.Await(() => card.IsInteractable());
        Click(card);
        yield return CoreTestSupport.Await(() => rig.Editing);
        yield return Frames(4);
        var earned = build.Reserve.Last();
        Assert.That(earned.Kind, Is.EqualTo(TelekineticPart.DMG));
        yield return Capture("RigEarned");
        var lastRow = new Vector2(1367, 401);
        var landing = core + new Vector2(62, 62);
        yield return RigEvent(EventType.MouseDown, lastRow);
        yield return RigEvent(EventType.MouseDrag, landing);
        yield return RigEvent(EventType.MouseUp, landing);
        Assert.That(build.At(new Vector2Int(1, -1)), Is.SameAs(earned));
        yield return RigEvent(EventType.KeyDown, landing, KeyCode.Delete);
        Assert.That(build.Reserve, Does.Contain(earned));
        Assert.That(build.ValidateInventory(), Is.True);
        Click(Reference<Button>(panel, "close"));
        yield return CoreTestSupport.Await(() => rewards.IsRewardQueueIdle);
        yield return Frames(3);
        yield return Capture("RigReturn");
        Assert.That(Time.timeScale, Is.GreaterThan(0));
    }

    private static IEnumerator RigEvent(EventType type, Vector2 position, KeyCode key = KeyCode.None, Vector2 delta = default)
    {
        EditorGUIUtility.QueueGameViewInputEvent(new Event
            { type = type, button = 0, mousePosition = position, keyCode = key, delta = delta });
        yield return Frames(3);
    }

    [UnityTest, Timeout(180000)]
    public IEnumerator RewardChoicesAndSectorExit()
    {
        StartIn(ScenePath);
        yield return new EnterPlayMode();
        yield return Depart();
        yield return CheckRewardChoices();
    }

    private static IEnumerator CheckRewardChoices()
    {
        var hero = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
        hero.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        ExperienceManager.Instance.AddXpGainPercent(-1f);

        var manager = UpgradeManager.Instance;
        var panel = Reference<UpgradePanelView>(manager, "upgradePanelView");
        Assert.That(Object.FindObjectsByType<UpgradePanelView>(FindObjectsInactive.Include,
            FindObjectsSortMode.None), Is.EqualTo(new[] { panel }));
        yield return CheckRewardCatalogue(panel);
        manager.ShowLevelUpChoices(2);
        yield return ChooseReward(panel, "RewardLevel");
        int completions = 0;
        manager.RequestNormalAnomalyChoices(() => completions++);
        yield return ChooseReward(panel, "RewardEvent", index: 1);
        Assert.That(completions, Is.EqualTo(1));
        yield return Subject42RewardProgressionTests.CheckChest();
        yield return CoreTestSupport.LeaveSectorViaExit(selectReward: false);
        var build = RunStateManager.Instance.OrbitalStationState.Telekinetic;
        var before = build.Items.Concat(build.Reserve).ToDictionary(item => item, item => item.Level);
        yield return ChooseReward(panel, "RewardSector", sector: true);
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<SurfaceMapView>() != null);
        var changes = build.Items.Concat(build.Reserve)
            .Select(item => item.Level - (before.TryGetValue(item, out var level) ? level : 1))
            .Where(change => change != 0);
        Assert.That(changes, Is.EqualTo(new[] { 1 }));
    }

    private static IEnumerator CheckRewardCatalogue(UpgradePanelView panel)
    {
        var language = LocalizationService.Instance;
        var original = language.CurrentLanguage;
        using var provider = new OrbitalRewardProvider(UpgradeManager.Instance.AllUpgrades.ToArray());
        float speed = Time.timeScale;
        Time.timeScale = 0f;
        try
        {
            foreach (var locale in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                language.SetLanguage(locale);
                var active = provider.GetActiveCatalogue(RunStateManager.Instance.OrbitalStationState);
                Assert.That(active, Is.Not.Empty);
                // Inspect conditional labels even if the starter lacks a saw or a second weapon.
                var conditional = new[] { OrbitalRewardKind.ContactDamage, OrbitalRewardKind.ContactSize, OrbitalRewardKind.RigLink };
                var rewards = conditional.Select(kind => provider.GetDefinition(kind)).Union(active).ToArray();
                for (int i = 0; i < rewards.Length; i += panel.CardViews.Count)
                {
                    var choices = rewards.Skip(i).Take(panel.CardViews.Count).ToArray();
                    panel.Show(2, choices, _ => Assert.Fail("Preview must not grant rewards."));
                    yield return CoreTestSupport.Await(() => panel.CardViews[0].GetComponent<Button>().IsInteractable());
                    yield return Capture("Rewards" + locale + i);
                    Assert.That(panel.CardViews.Count(c => c.isActiveAndEnabled), Is.EqualTo(choices.Length));
                    foreach (var text in panel.GetComponentsInChildren<TMPro.TMP_Text>())
                        Assert.That(text.isTextOverflowing || text.isTextTruncated, Is.False, $"{locale} {text.name} / {text.text}");
                }
            }
        }
        finally
        {
            panel.Hide();
            language.SetLanguage(original);
            Time.timeScale = speed;
        }
    }

    private static IEnumerator ChooseReward(UpgradePanelView panel, string capture, bool sector = false, int index = 0)
    {
        var manager = UpgradeManager.Instance;
        yield return CoreTestSupport.Await(() => panel.isActiveAndEnabled && manager.IsChoosingUpgrade);
        var cards = panel.CardViews.Where(c => c.isActiveAndEnabled).ToArray();
        Assert.That(cards.Length, Is.EqualTo(manager.DebugCurrentChoices.Count));
        Assert.That(cards.Length, Is.InRange(1, 3));
        yield return CoreTestSupport.Await(() => cards.All(c => c.GetComponent<Button>().IsInteractable()));
        yield return Frames(3);
        yield return Capture(capture);
        var button = cards[index].GetComponent<Button>();
        var pointer = PointAt(button);
        ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
        yield return new WaitForSecondsRealtime(.18f);
        yield return Capture(capture + "Hover");
        ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
        yield return new WaitForSecondsRealtime(.1f);
        yield return Capture(capture + "Pressed");
        ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);

        if (sector)
        {
            Click(button);
            yield break;
        }

        UpgradeData choice = manager.DebugCurrentChoices[index];
        UpgradeData granted = null;
        int grants = 0;
        void Record(UpgradeData item) { granted = item; grants++; }
        manager.DebugRewardCommitted += Record;
        try
        {
            Click(button);
            yield return RewardScenarioAssertions.FinishReward();
            Assert.That(grants, Is.EqualTo(1));
            Assert.That(granted, Is.SameAs(choice));
        }
        finally { manager.DebugRewardCommitted -= Record; }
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
            Assert.That(options.Select(b => b.name), Is.EquivalentTo(run.CurrentSector.RouteNode.Next
                .Select(n => $"Route location {n.SectorNumber}-{n.Row + 1}")));
            var from = run.CurrentSector.RouteNode;
            var cleared = map.GetComponentsInChildren<SurfaceMapNodeFeedback>()
                .Single(p => p.name == $"Route location {from.SectorNumber}-{from.Row + 1}");
            Assert.That(cleared.GetComponent<Button>(), Is.Null);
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

    private static BunkerStationType StationKind(BunkerStation station)
    {
        using var data = new SerializedObject(station);
        return (BunkerStationType)data.FindProperty("stationType").intValue;
    }

    private static BunkerInteractionArrow LaunchStation() =>
        Object.FindObjectsByType<BunkerInteractionArrow>(FindObjectsSortMode.None)
            .Single(a => a.Source is BunkerStation station && StationKind(station) == BunkerStationType.StartRun);

    private static IEnumerator CheckSettings(AudioSettingsPanel settings, string capture)
    {
        Assert.That(settings.IsOpen, Is.True);
        yield return Capture(capture);
        Click(Reference<Button>(settings, "backButton"));
        Assert.That(settings.IsOpen, Is.False);
        yield return Frames(2);
    }

    private static IEnumerator Depart()
    {
        yield return CoreTestSupport.Await(() => Ready(ScenePath) &&
            Object.FindFirstObjectByType<BunkerPlayerLoadoutController>().IsReady);
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        var pointer = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        pointer.enabled = false;
        var lift = LaunchStation();
        yield return Approach(lift.Source.transform.position);
        yield return Capture("Lift");
        Assert.That(lift.IsVisible && lift.Visual.isVisible, Is.True);
        Assert.That(pointer.TryInteractAt(lift.ClickPosition), Is.True);
        var map = Object.FindFirstObjectByType<SurfaceMapView>();
        yield return SelectFirstLocation(map);
        yield return Capture("Departure");
        Click(map.GetComponentsInChildren<Button>().Single(b => b.name == "Route confirm"));
        var picker = map.GetComponentInChildren<ExpeditionTaskPicker>();
        yield return Capture("LaunchTasks");
        CoreTestSupport.ChooseContract(picker);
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
        yield return Capture("CombatPause");
        pause.OpenSettings();
        yield return CheckSettings(pause.GetComponentInChildren<AudioSettingsPanel>(), "CombatSettings");
        Assert.That(pause.IsPaused && Time.timeScale == 0f, Is.True);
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
        var hero = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(hero.SpawnedCharacterData.Id, Is.EqualTo(CharacterId.Vika));
        AssertOriginalRig(hero.SpawnedPlayer, hero.SpawnedCharacterData.ProductionPrefab);
        hero.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        var types = new[] { "classic", "Flanker", "Breacher", "Shooter", "Bomber",
            "SpiderBlue", "SpiderBigGait", "SpiderDark", "default", "Tank" };
        var enemies = new List<(GameObject Actor, GameObject Source)>();
        for (int i = 0; i < types.Length; i++)
        {
            float angle = 2f * Mathf.PI * i / types.Length;
            var offset = new Vector3(Mathf.Cos(angle) * 7f, Mathf.Sin(angle) * 4f);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/prefabs/Enemies/p_Enemy_" + types[i] + ".prefab");
            var enemy = spawn.SpawnDebugEnemyAt(source, hero.SpawnedPlayer.transform.position + offset);
            enemies.Add((enemy, source));
        }
        yield return Frames(3);
        foreach (var (actorObject, source) in enemies) AssertOriginalEnemy(actorObject, source);
        yield return Capture("Crowd");
        yield return new WaitForSeconds(.26f);
        yield return Capture("CrowdLater");

        foreach (var (prefab, x) in new[] {
            ("p_Enemy_classic_start", -4f), ("BreakableShieldBearer", 0f), ("BreakableShieldShooter", 4f) })
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/Enemies/" + prefab + ".prefab");
            var enemy = spawn.SpawnDebugEnemyAt(source, hero.SpawnedPlayer.transform.position + new Vector3(x, -2f));
            yield return Frames(2);
            AssertOriginalEnemy(enemy, source);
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
            yield return Capture("Approach");
            yield return CoreTestSupport.Await(() => hero.CurrentHealth < initial);
            hero.DebugInvulnerable = true;
            yield return Capture("Contact");
            Object.Destroy(walker);

            var gunner = Spawn("Shooter", -5f, 1.8f);
            var ram = Spawn("Breacher", 8f, 2f);
            var chase = ram.GetComponent<EnemyChaseMovement>();
            var warning = Reference<LineRenderer>(chase, "ramTelegraph");
            var bomber = Spawn("Bomber", 1f, 0f);
            yield return Frames(2);
            Assert.That(Object.FindObjectsByType<EnemyProjectile>(FindObjectsSortMode.None)
                .Any(p => p.DebugTravelVelocity.sqrMagnitude > 0f &&
                    Vector2.Distance(p.transform.position, gunner.transform.position) < 3f), Is.True);
            yield return Capture("Fire");
            yield return CoreTestSupport.Await(() => warning.enabled);
            Assert.That(chase.CanDealContactDamage, Is.False);
            yield return Capture("Armed");
            yield return CoreTestSupport.Await(() => !warning.enabled && chase.CanDealContactDamage);
            yield return Capture("Ram");
            yield return CoreTestSupport.Await(() => bomber == null);
            Object.Destroy(ram);
            Object.Destroy(gunner);
            yield return Frames(12);

            var group = new[] { Spawn("classic", -6, 2), Spawn("SpiderDark", -3, 2),
                Spawn("Flanker", 0, 3), Spawn("default", 3, 2), Spawn("Tank", 6, 2) };
            yield return Frames(3);
            yield return Capture("BeforeHit");
            foreach (var unit in group)
            {
                var flash = unit.GetComponent<EnemyWhiteFlash>();
                var body = flash.TargetRenderer;
                Assert.That(body.enabled && body.gameObject.activeInHierarchy && body.isVisible, Is.True, unit.name);
                var hp = unit.GetComponent<EnemyHealth>();
                float before = hp.CurrentHealth;
                hp.TakeDamage(1, unit.transform.position + Vector3.left * .3f);
                Assert.That(hp.CurrentHealth, Is.LessThan(before), unit.name);
                Assert.That(body.sharedMaterial, Is.SameAs(Reference<Material>(flash, "flashMaterial")), unit.name);
            }
            yield return Frames(2);
            AssertVisibleBurst("BloodDrop");
            yield return Capture("Impact");
            yield return Frames(4);
            yield return Capture("Recovered");
            foreach (var unit in group)
                unit.GetComponent<EnemyHealth>().TakeDamage(500, unit.transform.position);
            yield return Frames(2);
            Assert.That(group.All(unit => unit == null), Is.True);
            AssertVisibleBurst("BloodBurst");
            yield return Capture("Fall");
            yield return Frames(8);
            yield return Capture("AfterFall");

            var biter = Spawn("SpiderBlue", -1.6f, 0);
            var spider = biter.GetComponent<EnemyWhiteFlash>().TargetRenderer;
            initial = hero.CurrentHealth;
            hero.DebugInvulnerable = false;
            yield return Capture("SpiderApproach");
            yield return CoreTestSupport.Await(() => hero.CurrentHealth < initial);
            hero.DebugInvulnerable = true;
            var frame = spider.sprite;
            yield return Capture("Bite");
            yield return CoreTestSupport.Await(() => spider.sprite != null && spider.sprite != frame);
            yield return Capture("SpiderResume");
        }
        finally { Time.captureDeltaTime = dt; }
    }

    private static void AssertOriginalEnemy(GameObject actor, GameObject prefab)
    {
        AssertOriginalRig(actor, prefab);
        var body = actor.GetComponent<EnemyWhiteFlash>().TargetRenderer;
        var source = prefab.GetComponent<EnemyWhiteFlash>().TargetRenderer;
        Assert.That(body.enabled && body.gameObject.activeInHierarchy && body.isVisible, Is.True, prefab.name);
        Assert.That(body.sprite, Is.Not.Null, prefab.name);
        // Animation advances the sprite frame but should retain the production atlas.
        Assert.That(AssetDatabase.GetAssetPath(body.sprite), Is.EqualTo(AssetDatabase.GetAssetPath(source.sprite)), prefab.name);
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
        var language = LocalizationService.Instance;
        var originalLanguage = language.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                language.SetLanguage(locale);
                yield return Capture("Route" + locale);
                var briefing = map.GetComponentInChildren<SurfaceRouteCard>();
                foreach (var label in briefing.GetComponentsInChildren<TMPro.TMP_Text>())
                    Assert.That(label.isTextOverflowing, Is.False, $"{locale} {label.name}: {label.text}");
                Assert.That(briefing.GetComponentInChildren<Button>().isActiveAndEnabled, Is.True);
            }
        }
        finally { language.SetLanguage(originalLanguage); }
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
            AssertOriginalEnemy(bot, prefab);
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
                    AssertOriginalEnemy(spider, source);
                    Assert.That(flash.TargetRenderer.sharedMaterial,
                        Is.SameAs(source.GetComponent<EnemyWhiteFlash>().TargetRenderer.sharedMaterial));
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
                        AssertOriginalEnemy(actor, spider);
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

    // Keep the production camera and station input. Skip traversal between unrelated rooms.
    private static IEnumerator Approach(Vector2 station)
    {
        var body = PlayerRuntimeReference.CachedPlayer.GetComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.zero;
        body.position = station + Vector2.down * 1.5f;
        body.transform.position = new Vector3(body.position.x, body.position.y, body.transform.position.z);
        Physics2D.SyncTransforms();
        yield return Frames(26);
    }

    private IEnumerator Tour()
    {
        yield return CoreTestSupport.Await(() => Ready(ScenePath) &&
            Object.FindFirstObjectByType<BunkerPlayerLoadoutController>().IsReady);
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        player = PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>();
        panels = BunkerContext.Instance.Panels;
        cursor = Object.FindFirstObjectByType<BunkerCursorInteractor>();
        var dt = Time.captureDeltaTime;
        try
        {
            Time.captureFramerate = 30;
            cursor.enabled = false;
            yield return Frames(32);
            yield return Capture("Hub");
            var origin = player.transform.position;
            player.MovementIntent = () => Vector2.up;
            yield return Frames(9);
            yield return Capture("HubWalk");
            player.MovementIntent = null;
            Assert.That(Vector2.Distance(origin, player.transform.position), Is.GreaterThan(.1f));

            var cat = Object.FindFirstObjectByType<CatPetInteractable>();
            yield return Approach(cat.transform.position);
            cat.Interact();
            yield return Frames(12);
            Assert.That(cat.GetComponent<CatWanderController>().State, Is.EqualTo(CatWanderController.CatState.Interacting));
            yield return Capture("Pet");

            var available = Object.FindObjectsByType<BunkerInteractionArrow>(FindObjectsSortMode.None)
                .Where(a => a.CanInteractNow).ToArray();
            Assert.That(available.Select(a => a.Source).Distinct().Count(), Is.EqualTo(available.Length));
            var windows = new HashSet<string>();
            foreach (var arrow in available)
            {
                string name = StationWindow(arrow.Source);
                if (name == null) continue;
                Assert.That(windows.Add(name), Is.True, name);
                yield return Visit(arrow, name);
            }
            Assert.That(windows, Is.EquivalentTo(new[] { "Launch", "Escape", "Operator", "Anomalies",
                "Subjects", "Armory", "Improvements", "Pinball", "Orbital Slot", "Roulette" }));

            var gallery = Object.FindFirstObjectByType<Subject42.Bunker.Gallery.EnemyGalleryController>();
            var ball = Object.FindObjectsByType<BallRollVisual>(FindObjectsSortMode.None)
                .Where(b => b.name == "EnemyGalleryBall")
                .OrderBy(b => Mathf.Abs(b.transform.position.x - gallery.transform.position.x)).First();
            // Stand beside the lane. Standing at the target blocks the shot in the original room.
            Vector2 lane = Vector2.Lerp(ball.transform.position, gallery.transform.position, .65f);
            yield return Approach(lane + Vector2.left * 3f);
            yield return Capture("Gallery");
            int page = gallery.CurrentIndex;
            ball.Kick(gallery.transform.position - ball.transform.position, ball.maxPower);
            yield return CoreTestSupport.Await(() => gallery.CurrentIndex != page);
            yield return Capture("GalleryNext");
            var pause = Object.FindFirstObjectByType<PauseMenuUI>();
            pause.Pause();
            Assert.That(pause.IsPaused, Is.True);
            yield return Capture("Pause");
            pause.OpenSettings();
            yield return CheckSettings(pause.GetComponentInChildren<AudioSettingsPanel>(), "Settings");
            pause.Resume();
            Assert.That(pause.IsPaused, Is.False);
        }
        finally
        {
            player.MovementIntent = null;
            cursor.enabled = true;
            Time.captureDeltaTime = dt;
        }
    }

    private static string StationWindow(MonoBehaviour source) => source switch
    {
        MissionProvider => "Operator",
        ArcadeGameStation cabinet => Reference<ArcadeMinigame>(cabinet, "game") switch
        {
            AnomalyPinball => "Pinball",
            EuropeanRoulette => "Roulette",
            _ => null
        },
        BunkerStation station => StationKind(station) switch
        {
            BunkerStationType.StartRun => "Launch",
            BunkerStationType.EscapeProtocol => "Escape",
            BunkerStationType.AnomalyStabilizer => "Anomalies",
            BunkerStationType.CharacterSelection => "Subjects",
            BunkerStationType.WeaponSelection => "Armory",
            BunkerStationType.Upgrade => "Improvements",
            BunkerStationType.OrbitalSlot => "Orbital Slot",
            _ => null
        },
        _ => null
    };

    private IEnumerator Visit(BunkerInteractionArrow arrow, string name)
    {
        yield return Approach(arrow.Source.transform.position);
        if (name == "Improvements" || name == "Anomalies")
        {
            Assert.That(player.GetComponent<PlayerInteractor>().GetCurrentInteractable(), Is.SameAs(arrow.Source), name);
            yield return Capture(name + "Approach");
        }
        Assert.That(arrow.IsVisible && arrow.Visual.isVisible, Is.True, name);
        var hit = arrow.Source.GetComponentsInChildren<BunkerInteractableCollider>()
            .First(c => !c.TryGetComponent<BunkerInteractionArrow>(out _) && c.GetComponent<Collider2D>().enabled);
        Vector2 cabinet = hit.GetComponent<Collider2D>().bounds.center;
        cursor.UpdateHoverAt(arrow.ClickPosition);
        Assert.That(arrow.IsHovered, Is.True, name);
        Assert.That(cursor.TryInteractAt(arrow.ClickPosition), Is.True, name);
        yield return Frames(16);
        Assert.That(panels.IsAnyPanelOpen, Is.True, name);
        Assert.That(cursor.TryInteractAt(cabinet), Is.False, name);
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
        Assert.That(cursor.TryInteractAt(cabinet), Is.True, name + " body");
        yield return Frames(4);
        Assert.That(panels.IsAnyPanelOpen, Is.True, name);
        panels.CloseAll(false);
        yield return Frames(5);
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
        Assert.That(AssetDatabase.GetAssetPath(Reference<SurfaceRoutePresentation>(map, "routePrefab")),
            Is.EqualTo("Assets/_Project/prefabs/UI/SurfaceMap/PF_RouteControls.prefab"));
        Assert.That(map.GetComponentsInChildren<SurfaceRouteCard>(true).Length, Is.EqualTo(1));
        var hidden = map.GetComponentsInChildren<SurfaceMapPlate>().Single(p => p.name == "Route location 5-1");
        Assert.That(hidden.raycastTarget, Is.False);
        Assert.That(hidden.GetComponent<SurfaceMapNodeFeedback>(), Is.Null);
        Assert.That(hidden.GetComponent<Button>(), Is.Null);
        yield return Capture("RouteOverview");

        Click(first);
        var briefing = map.GetComponentInChildren<SurfaceRouteCard>();
        var launch = briefing.GetComponentInChildren<Button>();
        var frame = first.transform.parent.GetComponentsInChildren<SurfaceMapPlate>()
            .Single(p => p.name == "Route selection outline");
        var title = Reference<TMPro.TMP_Text>(briefing, "title");
        string selectedTitle = title.text;
        var preview = map.GetComponentsInChildren<SurfaceMapNodeFeedback>()
            .Single(p => p.name == "Route location 2-2");
        Assert.That(preview.GetComponent<Button>(), Is.Null);
        Assert.That(RaycastAt((RectTransform)preview.transform, out var pointer), Is.SameAs(preview.gameObject));
        ExecuteEvents.Execute(preview.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
        Assert.That(title.text, Is.Not.EqualTo(selectedTitle));
        Assert.That(launch.isActiveAndEnabled, Is.False);
        Assert.That(briefing.GetComponent<Image>().raycastTarget, Is.False);
        yield return Capture("RoutePreview");
        ExecuteEvents.Execute(preview.gameObject, pointer, ExecuteEvents.pointerExitHandler);
        Assert.That(frame.isActiveAndEnabled, Is.True);
        Assert.That(title.text, Is.EqualTo(selectedTitle));
        Assert.That(launch.isActiveAndEnabled, Is.True);
    }

    // Test the visible face of the control, including any artwork layered over it.
    private static Button RaycastButton(Button button, out PointerEventData pointer)
    {
        var hit = RaycastAt((RectTransform)button.transform, out pointer);
        return hit == null ? null : hit.GetComponentInParent<Button>();
    }

    private static GameObject RaycastAt(RectTransform rect, out PointerEventData pointer)
    {
        Canvas.ForceUpdateCanvases();
        var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        pointer = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center)),
            button = PointerEventData.InputButton.Left
        };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        return hits.Count == 0 ? null : hits[0].gameObject;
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
