#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using Subject42.DebugLabs.Telekinetic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;

// Bounded visual fixture. It runs in the existing user Editor and captures its real Game View.
// No scene/prefab saving, no player builds, no changes to the persistent profile.
public sealed partial class TelekineticVisualCorrectionTests
{
    public const string Output="Artifacts/GeneratedQA/TelekineticVisualCorrection";
    private const string SceneKey="Subject42.TelekineticVisualCorrection.SceneSetup";
    private const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    [Serializable] private sealed class SceneRecord { public string Path; public bool Loaded,Active; }
    [Serializable] private sealed class SceneSetupData { public SceneRecord[] Scenes; }
    private static string Phase => File.Exists(Output+"/phase.txt") ? File.ReadAllText(Output+"/phase.txt").Trim() : "before";
    private static string CapturePath(string name) => Output+"/"+Phase+"-"+name+".png";

    [Test] public void ConstructorHintIsAuthoredWithStandardHudAndCursor()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/HUD/GameplayHUD.prefab");
        var hud=prefab.GetComponentInChildren<HUDManager>(true);
        var hint=prefab.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t=>t.name=="ConstructorHint");
        Assert.That(hint,Is.Not.Null,"Tab must be an authored HUD object visible in Edit Mode, not rig OnGUI");
        Assert.That(hint.gameObject.activeSelf,Is.True);
        var button=hint.GetComponent<UnityEngine.UI.Button>(); Assert.That(button,Is.Not.Null);
        Assert.That(button.targetGraphic.raycastTarget,Is.True);
        Assert.That(button.onClick.GetPersistentEventCount(),Is.EqualTo(1));
        Assert.That(hint.GetComponent<CanvasGroup>().alpha,Is.EqualTo(1),"Authored Edit Mode visibility");
        var data=new SerializedObject(hud);
        var gold=(HudIconNumber)data.FindProperty("goldCounter").objectReferenceValue;
        var vitals=(Component)data.FindProperty("combatVitals").objectReferenceValue;
        Assert.That(gold.transform.IsChildOf(vitals.transform),Is.True);
        // The compact HUD puts gold in Combat vitals. Tab shares the RunCounters column with kills.
        var kills=(HudIconNumber)data.FindProperty("killsCounter").objectReferenceValue;
        Assert.That(hint.parent,Is.SameAs(kills.transform.parent));
        Assert.That(hint.parent.name,Is.EqualTo("RunCounters"));
        Assert.That(button.targetGraphic.color,Is.EqualTo(kills.GetComponentInChildren<UnityEngine.UI.Image>().color));
        var label=hint.GetComponentInChildren<TMPro.TMP_Text>(); Assert.That(label.text,Is.EqualTo("Tab"));
        Assert.That(label.font,Is.EqualTo(kills.GetComponentInChildren<TMPro.TMP_Text>().font));
        Assert.That(hint.GetComponentsInChildren<UnityEngine.UI.Image>().Single(i=>i.name=="Icon").sprite,Is.Not.Null);
        var hintReference=new SerializedObject(hud).FindProperty("constructorHint");
        Assert.That(((Component)hintReference.objectReferenceValue).transform,Is.EqualTo(hint));
        var scene=EditorSceneManager.OpenPreviewScene("Assets/_Project/Scenes/MainBuild/MVP.unity");
        try
        {
            var sceneHint=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<ConstructorHudHint>(true)).Single();
            Assert.That(sceneHint.gameObject.activeInHierarchy,Is.True,"MVP Edit Mode inherits the authored hint");
            Assert.That(sceneHint.GetComponent<CanvasGroup>().alpha,Is.EqualTo(1));
            var sceneHud=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<HUDManager>(true)).Single();
            var hudData=new SerializedObject(sceneHud);
            Assert.That(hudData.FindProperty("timerText").objectReferenceValue,Is.Not.Null,"Keep the existing timer source ID");
            var pause=(PauseMenuUI)hudData.FindProperty("pauseMenu").objectReferenceValue;
            Assert.That(pause,Is.Not.Null,"Keep the existing pause source ID");
            Assert.That(new SerializedObject(pause).FindProperty("characterSpawner").objectReferenceValue,Is.Not.Null,"MVP override still resolves to authored PauseMenuUI");
            var upgrades=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<UpgradeManager>(true)).Single();
            Assert.That(new SerializedObject(upgrades).FindProperty("pauseMenu").objectReferenceValue,Is.SameAs(pause));
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    [Test] public void SectorConditionIsAuthoredAndNonInteractive()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/HUD/GameplayHUD.prefab");
        var hud=prefab.GetComponentInChildren<HUDManager>(true);
        var vitals=(Component)new SerializedObject(hud).FindProperty("combatVitals").objectReferenceValue;
        var row=vitals.transform.Find("Sector condition");
        Assert.That(row, Is.Not.Null, "Active sector condition needs its own compact authored readout.");
        Assert.That(row.gameObject.activeSelf, Is.False, "Neutral sectors should have no empty label.");
        var text=row.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
        Assert.That(text, Is.Not.Null);
        Assert.That(new SerializedObject(vitals).FindProperty("conditionText").objectReferenceValue, Is.SameAs(text));
        Assert.That(row.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Any(graphic=>graphic.raycastTarget), Is.False);
    }

    [SetUp] public void PreserveEditor()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode) return; // NUnit repeats setup after EnterPlayMode's domain reload.
        for(int i=0;i<SceneManager.sceneCount;i++)
            Assert.That(SceneManager.GetSceneAt(i).isDirty,Is.False,"Preserve unsaved scene edits before visual verification: "+SceneManager.GetSceneAt(i).path);
        Directory.CreateDirectory(Output);
        SessionState.SetString(SceneKey,JsonUtility.ToJson(new SceneSetupData { Scenes=EditorSceneManager.GetSceneManagerSetup().Select(scene=>new SceneRecord { Path=scene.path,Loaded=scene.isLoaded,Active=scene.isActive }).ToArray() }));
        BunkerDebugTools.SetGameView1600();
    }
    [UnityTearDown] public IEnumerator RestoreEditor()
    {
        if(Application.isPlaying) yield return new ExitPlayMode();
        PlayerPrefs.EndSandbox();
        string setup=SessionState.GetString(SceneKey,"");
        if(!string.IsNullOrEmpty(setup))
        {
            var scenes=JsonUtility.FromJson<SceneSetupData>(setup).Scenes;
            if(scenes!=null && scenes.Any(scene=>scene.Loaded) && scenes.Count(scene=>scene.Active)==1)
                EditorSceneManager.RestoreSceneManagerSetup(scenes.Select(scene=>new SceneSetup { path=scene.Path,isLoaded=scene.Loaded,isActive=scene.Active }).ToArray());
        }
        SessionState.EraseString(SceneKey);
    }
    [UnityTest,Timeout(45000)] public IEnumerator LabReference()
    {
        EditorSceneManager.OpenScene(TelekineticConstructorLab.ScenePath);
        yield return new EnterPlayMode();
        yield return CaptureLab();
    }
    private static IEnumerator CaptureLab()
    {
        yield return CoreTestSupport.Await(()=>Object.FindFirstObjectByType<TelekineticConstructorLab>() is {Player:not null,Construction:not null});
        var lab=Object.FindFirstObjectByType<TelekineticConstructorLab>();
        lab.EnemyDensity=0;
        foreach(int preset in new[]{3,4})
        {
            lab.LoadPreset(preset);
            string name=preset==3?"compact":"heavy";
            File.WriteAllText(Output+"/"+name+"-layout.json",JsonUtility.ToJson(lab.Build,true));
            Select(lab,lab.Build.Items.First(c=>c.Kind==TelekineticPart.Crit));
            yield return Capture("lab-"+name);
        }
        Dump(lab.Player.transform,"lab-sorting");
    }
    [UnityTest,Timeout(75000)] public IEnumerator ProductionViews()
    {
        PlayerPrefs.BeginSandbox(false);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey,1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey,1);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        yield return CaptureProduction();
    }

    [UnityTest, Timeout(75000)]
    public IEnumerator DirectedLabWeaponPresetsFireAndReset()
    {
        EditorSceneManager.OpenScene(DirectedStationLab.ScenePath);
        yield return new EnterPlayMode();
        yield return CheckDirectedPresets();
    }

    private static IEnumerator CheckDirectedPresets()
    {
        var lab = Object.FindFirstObjectByType<DirectedStationLab>();
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        Assert.That(AudioService.Instance, Is.Not.Null);
        foreach (int index in new[] { 3, 4, 5, 6, 7, 8, 0 })
        {
            typeof(DirectedStationLab).GetMethod("SelectPreset", Hidden).Invoke(lab, new object[] { index });
            var rig = station.Rig;
            var build = rig.Build;
            Assert.That(build.ValidateInventory(), Is.True);
            if (index == 8)
            {
                Assert.That(rig.LinkedWeapons(build.Items.Single(m => m.Kind == TelekineticPart.Link)), Is.EqualTo(2));
                var target = (EnemyHealth)typeof(DirectedStationLab).GetMethod("SpawnEnemy", Hidden).Invoke(lab,
                    new object[] { new Vector2(6.5f, -.4f) });
                var tick = typeof(DirectedStationLab).GetMethod("TickRig", Hidden);
                tick.Invoke(lab, new object[] { .17f, Vector2.right * 10 });
                Assert.That(target.CurrentHealth, Is.EqualTo(24));
                Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
                tick.Invoke(lab, new object[] { .23f, Vector2.right * 10 });
                Assert.That(target.CurrentHealth, Is.EqualTo(12), "Two GUNs and LINK I");
                Assert.That(rig.ActiveLinkMarks, Is.Zero);
                yield return Capture("directed-9");
                continue;
            }
            var gun = build.Items.Single(item => item.IsWeapon);
            Assert.That(build.Neighbours(gun).Count(), Is.EqualTo(index == 0 ? 0 : 2));
            Assert.That(rig.EchoShots, Is.Zero);
            Debug.Log($"[Preset {index + 1}] {gun.Kind} " + Ui(rig, "CompactEffect", gun));
            if (gun.Kind == TelekineticPart.Saw)
            {
                yield return Frames(2);
                Assert.That(gun.Shots, Is.Zero, "A blade in empty space has not struck anything");
                Assert.That(gun.Center.magnitude, index == 6 ? Is.LessThan(2f) : Is.GreaterThan(3f));
                var disk = rig.Construction.Find(TelekineticBuild.Label(gun.Kind) + " #" + gun.Id);
                typeof(DirectedStationLab).GetMethod("SpawnEnemy", Hidden).Invoke(lab,
                    new object[] { (Vector2)disk.position - Vector2.up * .4f });
            }
            yield return CoreTestSupport.Await(() => gun.Shots > 0);
            yield return Capture("directed-" + (index + 1));
            if (gun.Kind == TelekineticPart.Sniper)
                yield return CoreTestSupport.Await(() => rig.EchoShots > 0);
        }
    }

    [UnityTest, Timeout(75000)]
    public IEnumerator BunkerIdleCycleAndVikaFacing()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        yield return CheckBunkerAnimation();
    }

    private static void OpenStartScreen()
    {
        PlayerPrefs.BeginSandbox(false);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
    }

    private static IEnumerator SelectVika()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true }
            && !SceneTransitionOverlay.IsTransitioning);
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>(
            "Assets/_Project/Data/Characters/03_Vika.asset"));
        yield return null;
    }

    private static IEnumerator CheckBunkerAnimation()
    {
        var npc = SceneManager.GetActiveScene().GetRootGameObjects().Single(go => go.name == "Drunkard1");
        var animator = npc.GetComponentInChildren<Animator>();
        var sleep = animator.transform.Find("p_fx_Z").GetComponent<ParticleSystem>();
        var sprite = animator.transform.Find("Drunkard1").GetComponent<SpriteRenderer>();
        var player = PlayerRuntimeReference.CachedPlayer;
        var movement = player.GetComponent<CharacterMovement2D>();
        player.GetComponent<Rigidbody2D>().position = npc.transform.position + Vector3.right * 3f;
        Physics2D.SyncTransforms();
        movement.MovementIntent = () => Vector2.right;
        yield return Frames(4);
        Assert.That(movement.VisualRoot.localScale.x, Is.LessThan(0));
        movement.MovementIntent = () => Vector2.left;
        yield return Frames(6);
        Assert.That(movement.VisualRoot.localScale.x, Is.GreaterThan(0));
        Assert.That(movement.VisualRoot.gameObject.activeInHierarchy, Is.True);
        movement.MovementIntent = () => Vector2.zero;
        foreach (var state in new[] { "animDrunk1", "animFall1", "animSleep1", "animWake1", "animIlde1" })
        {
            yield return CoreTestSupport.Await(() => animator.GetCurrentAnimatorStateInfo(0).IsName(state)
                && animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= (state == "animSleep1" ? 1.5f : .38f));
            Assert.That(sleep.gameObject.activeInHierarchy, Is.EqualTo(state == "animSleep1"), state);
            Assert.That(sprite.isVisible, Is.True, state);
            yield return Capture("bunker-" + state);
        }
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator ConstructorFootprintsAndAreaGrowthInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        yield return VerifyConstructorUi(player.Station);
        yield return VerifyPausedEcho(player.Station);
    }

    private static IEnumerator VerifyPausedEcho(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        var gun = rig.Build.Items.Single(item => item.IsWeapon);
        yield return Grant(station, OrbitalRewardKind.RigEcho);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        var anchor = gun.Position + Vector2Int.right;
        Assert.That(rig.Place(TelekineticPart.Echo, anchor), Is.True, rig.Build.Message);
        var module = rig.Build.At(anchor);
        Assert.That(rig.LinkedWeapons(module), Is.EqualTo(1));
        int shots = gun.Shots;
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(() => gun.Shots > shots);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        int echoes = rig.EchoShots;
        float remaining = gun.ShotRemaining;
        Assert.That(rig.Remove(module), Is.True);
        yield return new WaitForSecondsRealtime(rig.Modules.EchoDelay + .1f);
        Assert.That(rig.EchoShots, Is.EqualTo(echoes));
        Assert.That(gun.ShotRemaining, Is.EqualTo(remaining));
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(() => rig.EchoShots == echoes + 1);
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator ConstructorRebuildsTheSameEightPartsInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        // A saved LinkNode pair must be shown as two FR and granted once, in the sandbox.
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", 5);
        Object.FindFirstObjectByType<BunkerPanelManager>().OpenOrbitalSlot();
        yield return Capture("grid-bonus");
        Object.FindFirstObjectByType<BunkerOrbitalSlotPanel>().Hide();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        yield return VerifyTwoLayouts();
    }

    private static IEnumerator VerifyTwoLayouts()
    {
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        var station = player.Station;
        var rig = station.Rig;
        var build = rig.Build;
        Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None));
        Assert.That(build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
        Assert.That(build.Reserve.Select(i => i.Kind), Is.EqualTo(new[] { TelekineticPart.FR, TelekineticPart.FR }));
        var parts = UpgradeManager.Instance.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Select(card => OrbitalRewardProvider.GetRigPart(card.RewardKind))
            .Where(part => part.HasValue).Select(part => part.Value);
        Assert.That(parts, Is.EquivalentTo(new[] {
            TelekineticPart.Pistol, TelekineticPart.Shotgun, TelekineticPart.Sniper, TelekineticPart.Saw,
            TelekineticPart.FR, TelekineticPart.DMG, TelekineticPart.RIC, TelekineticPart.Pierce,
            TelekineticPart.Splash, TelekineticPart.Chain, TelekineticPart.Echo, TelekineticPart.Slow, TelekineticPart.Knock
        }));
        for (int i = 0; i < 3; i++) yield return Grant(station, OrbitalRewardKind.Pistol);
        for (int i = 0; i < 2; i++) yield return Grant(station, OrbitalRewardKind.FireRateLink);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(build.AvailableRadius, Is.EqualTo(2));
        var owned = build.Items.Concat(build.Reserve).ToArray();
        Assert.That(owned.Length, Is.EqualTo(8));
        float angle = rig.Angle;
        var gun = build.Items.Single();
        float cooldown = gun.ShotRemaining;
        EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView")).Focus();
        yield return Frames(3);
        Vector2 modules = new(1240, 195);
        Vector2 weapons = new(140, 195);
        Vector2 right = UiCell(rig, Vector2Int.right).center;
        Vector2 outer = UiCell(rig, Vector2Int.right * 2).center;
        yield return GameViewEvent(EventType.KeyDown, right, key: KeyCode.F);
        Assert.That(rig.AutoRotate, Is.False);
        yield return GameViewEvent(EventType.MouseDown, modules);
        yield return GameViewEvent(EventType.MouseDrag, UiCell(rig, gun.Position).center);
        yield return Capture("grid-exchange");
        yield return GameViewEvent(EventType.MouseUp, UiCell(rig, gun.Position).center);
        Assert.That(build.Reserve, Does.Contain(gun), "Stock exchange preserves the original GUN");
        foreach (var side in TelekineticBuild.Sides)
            if (build.At(side) == null) Assert.That(rig.Place(TelekineticPart.FR, side), Is.True);
        yield return GameViewEvent(EventType.MouseDown, weapons);
        yield return GameViewEvent(EventType.MouseDrag, outer);
        yield return GameViewEvent(EventType.ScrollWheel, outer, Vector2.up);
        yield return Capture("grid-aim");
        Assert.That(gun.AimSteps, Is.Zero, "A preview cannot alter the real item");
        Assert.That(build.Reserve, Does.Contain(gun));
        yield return GameViewEvent(EventType.MouseUp, outer);
        Assert.That(build.At(Vector2Int.right * 2), Is.SameAs(gun));
        Assert.That(gun.AimSteps, Is.EqualTo(7));
        yield return GameViewEvent(EventType.MouseDown, outer);
        yield return GameViewEvent(EventType.ScrollWheel, outer, Vector2.down);
        yield return GameViewEvent(EventType.MouseUp, outer);
        Assert.That(gun.AimSteps, Is.Zero);
        foreach (var side in TelekineticBuild.Sides)
            if (side != Vector2Int.right) Assert.That(rig.Place(TelekineticPart.Pistol, side * 2), Is.True);
        Assert.That(build.Items, Is.EquivalentTo(owned));
        Assert.That(build.Items.Where(i => i.IsModule).All(i => rig.LinkedWeapons(i) == 1), Is.True);
        yield return Capture("grid-cross");

        string before = JsonUtility.ToJson(build);
        Vector2 gap = UiCell(rig, new Vector2Int(-1, 1)).center;
        yield return GameViewEvent(EventType.MouseDown, right);
        yield return GameViewEvent(EventType.MouseDrag, gap);
        yield return Capture("grid-disconnect");
        yield return GameViewEvent(EventType.MouseUp, gap);
        Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before));
        Assert.That(build.Disconnected, Does.Contain(gun.Position));
        yield return GameViewEvent(EventType.MouseDown, outer);
        yield return GameViewEvent(EventType.MouseUp, outer);
        yield return GameViewEvent(EventType.KeyDown, outer, key: KeyCode.Delete);
        Assert.That(build.Reserve.Single(), Is.SameAs(gun));
        StowAll(rig);

        InstallBattery(rig);
        Assert.That(build.Items, Is.EquivalentTo(owned));
        Assert.That(build.Items.Where(i => i.IsWeapon).All(i => Mathf.Abs(Mathf.DeltaAngle(i.Heading, 0)) < .01f), Is.True);
        Assert.That(rig.LinkedWeapons(build.At(Vector2Int.right)), Is.EqualTo(2));
        Assert.That(gun.ShotRemaining, Is.EqualTo(cooldown));
        Assert.That(rig.Angle, Is.EqualTo(angle));
        yield return Capture("grid-battery");

        station.Interaction.CloseConstructor();
        yield return Capture("grid-battery-combat");
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Angle, Is.EqualTo(angle));

        var keeper = build.At(Vector2Int.right);
        Assert.That(rig.Remove(build.At(new Vector2Int(1, 2))), Is.True);
        yield return GameViewEvent(EventType.MouseDown, right);
        yield return GameViewEvent(EventType.MouseUp, right);
        yield return GameViewEvent(EventType.KeyDown, right, key: KeyCode.M);
        yield return Capture("grid-merge");
        yield return GameViewEvent(EventType.MouseDown, modules);
        yield return GameViewEvent(EventType.MouseUp, modules);
        Assert.That(build.At(Vector2Int.right), Is.SameAs(keeper));
        Assert.That(keeper.Level, Is.EqualTo(2));
        Assert.That(build.Reserve, Is.Empty);
        Assert.That(build.Items.Count, Is.EqualTo(7));
        Assert.That(build.ValidateInventory(), Is.True);
        yield return Capture("grid-merged");
        station.Interaction.CloseConstructor();
        Assert.That(rig.Angle, Is.EqualTo(angle));
        yield return Capture("grid-combat");
    }

    [UnityTest, Timeout(75000)]
    public IEnumerator VikaDashHitAndWeaponVolleysInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        yield return CheckCombatAnimation();
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator FourWeaponRolesInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckWeaponRoles);
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator WeaponMergeCombatInMvp()
    {
        OpenStartScreen();
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(MeasureWeaponMerges);
    }

    private static IEnumerator MeasureWeaponMerges(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var build = rig.Build;
        var target = WeaponTarget();
        yield return null;
        Assert.That(rig.UsesDirectedAim, Is.True);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        StowAll(rig);
        station.Interaction.CloseConstructor();

        // Fixed aim and frozen AI. Step synchronously so automatic Update and knockback
        // cannot move the target between the first and last pellet of a sample.
        const float dt = 1f / 60;
        int hits = 0;
        target.HitFeedback += (_, _, _) => hits++;
        foreach (var kind in new[] { Part.Pistol, Part.Shotgun, Part.Sniper })
        {
            float previous = 0;
            for (int level = 1; level <= 3; level++)
            {
                foreach (int count in level == 3 ? new[] { 1 } : new[] { 1, 2 })
                {
                    Assert.That(station.Interaction.OpenConstructor(), Is.True);
                    StowAll(rig);
                    station.State.TelekineticAngle = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (!build.Reserve.Any(p => p.Kind == kind)) build.Grant(kind);
                        int width = kind == Part.Pistol ? 1 : 2;
                        Assert.That(rig.Place(kind, new Vector2Int(i == 0 ? 1 : -width, 0), width - 1), Is.True, build.Message);
                        var gun = build.Items.Last();
                        gun.Level = level;
                        gun.ShotRemaining = 60;
                    }
                    station.Interaction.CloseConstructor();
                    var cursor = (Vector2)station.Owner.Transform.position + Vector2.right * 20;
                    void Step() => rig.TickDirected(dt, cursor, true);
                    Step();
                    var views = (Dictionary<int, GameObject>)typeof(TelekineticRig).GetField("views", Hidden).GetValue(rig);
                    var front = build.Items.First();
                    var origin = (Vector2)views[front.Id].transform.position + Vector2.right * .3f;
                    var settings = rig.Settings(front);
                    foreach (float distance in new[] { .8f, 3.6f, settings.Range + .9f, settings.Range * 1.15f + .9f })
                    {
                        AlignEnemy(target, origin + Vector2.right * distance);
                        target.SetRuntimeMaxHealth(1000);
                        hits = 0;
                        foreach (var gun in build.Items) gun.ShotRemaining = 0;
                        Step();
                        foreach (var gun in build.Items) gun.ShotRemaining = 60;
                        for (int i = 0; i < 120; i++) Step();
                        float damage = 1000 - target.CurrentHealth;
                        int impacts = hits;
                        int frames = 0, to30 = 0, to100 = 0;
                        // Time to deal 30, 100 and 450 damage without killing the reusable production enemy.
                        if (distance <= 3.6f)
                        {
                            Assert.That(damage, Is.Positive, $"{kind} L{level} x{count} at {distance}");
                            target.SetRuntimeMaxHealth(1000);
                            foreach (var gun in build.Items) gun.ShotRemaining = 0;
                            while (target.CurrentHealth > 550.001f && frames < 5400)
                            {
                                Step();
                                frames++;
                                if (to30 == 0 && target.CurrentHealth <= 970.001f) to30 = frames;
                                if (to100 == 0 && target.CurrentHealth <= 900.001f) to100 = frames;
                            }
                            Assert.That(frames, Is.LessThan(5400));
                            foreach (var gun in build.Items) gun.ShotRemaining = 60;
                            for (int i = 0; i < 120; i++) Step();
                        }
                        Debug.Log(FormattableString.Invariant($"[MergeBench] {kind} L{level} x{count} d={distance:F2} hits={impacts} dmg={damage:F2} t30={to30 * dt:F3} t100={to100 * dt:F3} t450={frames * dt:F3} interval={settings.FireInterval:F3}"));
                        if (count == 1 && distance > 3.6f)
                            Assert.That(impacts > 0, Is.EqualTo(level >= (distance > settings.Range + 1f ? 3 : 2)), $"{kind} L{level} at {distance}");
                        if (count == 1 && distance == .8f)
                        {
                            if (level > 1) Assert.That(damage, Is.EqualTo(previous * 1.8f).Within(.01f));
                            previous = damage;
                        }
                    }
                }
            }
        }
    }

    [UnityTest, Timeout(300000)]
    public IEnumerator MovingWeaponMergesInMvp()
    {
        OpenStartScreen();
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(MeasureMovingMerges);
    }

    private static IEnumerator MeasureMovingMerges(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var build = rig.Build;
        Vector2 start = station.Owner.Transform.position;
        EnemyDebugAiFreeze.SetFrozen(false);
        foreach (var kind in new[] { Part.Pistol, Part.Shotgun, Part.Sniper })
        for (int level = 1; level <= 3; level++)
        foreach (int count in level == 3 ? new[] { 1 } : new[] { 1, 2 })
        {
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            StowAll(rig);
            station.State.TelekineticAngle = 0;
            for (int i = 0; i < count; i++)
            {
                if (!build.Reserve.Any(p => p.Kind == kind)) build.Grant(kind);
                // Install at the intended quality so the rendered body matches the firing profile.
                build.Reserve.First(p => p.Kind == kind).Level = level;
                int width = kind == Part.Pistol ? 1 : 2;
                Assert.That(rig.Place(kind, new Vector2Int(i == 0 ? 1 : -width, 0), width - 1), Is.True);
                build.Items.Last().ShotRemaining = 60;
            }
            station.Interaction.CloseConstructor();
            station.TestRigAimWorld = start + Vector2.right * 7;
            ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
            yield return Frames(3);
            var pack = Enumerable.Range(-2, 5).Select(i => Pursuer(start + new Vector2(7, i * .85f))).ToArray();
            yield return Frames(12);
            Assert.That(pack.Any(e => e.transform.position.x < start.x + 6.95f), Is.True, "AI must actually advance");
            foreach (var enemy in pack) enemy.SetRuntimeMaxHealth(30);
            int hits = 0;
            foreach (var enemy in pack) enemy.HitFeedback += (_, _, _) => hits++;
            int shots = rig.ShotsFired;
            foreach (var gun in build.Items) gun.ShotRemaining = 0;
            string label = $"{kind}-{level}x{count}";
            float until = Time.time + 4f;
            bool captured = false;
            while (Time.time < until)
            {
                var nearest = pack.Where(e => e != null && !e.IsDead)
                    .OrderBy(e => ((Vector2)e.transform.position - start).sqrMagnitude).FirstOrDefault();
                if (nearest != null) station.TestRigAimWorld = nearest.transform.position;
                if (!captured && count == 1 && rig.ShotsFired > shots)
                {
                    captured = true;
                    yield return Capture("moving-" + label, 1600, 900, 0);
                }
                yield return null;
            }
            int kills = pack.Count(e => e == null || e.IsDead);
            float loss = pack.Sum(e => e == null || e.IsDead ? 30f : 30f - e.CurrentHealth);
            Debug.Log($"[Moving42] {label} shots={rig.ShotsFired - shots} hits={hits} kills={kills} damage={loss:F1}");
            Assert.That(rig.ShotsFired, Is.GreaterThan(shots));
            foreach (var enemy in pack) if (enemy != null) Object.Destroy(enemy.gameObject);
            yield return null;
        }
    }

    [UnityTest, Timeout(420000)]
    public IEnumerator MovingModuleMergesInMvp()
    {
        OpenStartScreen();
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(MeasureMovingModules);
    }

    private static IEnumerator MeasureMovingModules(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var build = rig.Build;
        Vector2 start = station.Owner.Transform.position;
        EnemyDebugAiFreeze.SetFrozen(false);
        int fps = Environment.GetCommandLineArgs().Contains("-module30fps") ? 30 : 60;
        Time.captureFramerate = fps;
        var rows = new List<string> { "part,level,count,secondaryHP,frames,shots,hits,kills,damage,advance" };
        foreach (var kind in new[] { Part.Pistol, Part.DMG, Part.FR, Part.Slow, Part.Knock, Part.Link, Part.Pierce,
                     Part.RIC, Part.Splash, Part.Echo, Part.Chain })
        foreach (int hp in kind == Part.Chain ? new[] { 7, 9 } : new[] { 500 })
        for (int level = 1; level <= (kind == Part.Pistol ? 1 : 3); level++)
        foreach (int count in kind == Part.Pistol ? new[] { 0 } : level == 3 ? new[] { 1 } : new[] { 1, 2 })
        {
            string label = $"{kind},{level},{count},{hp}";
            Assert.That(station.Interaction.OpenConstructor(), Is.True, label);
            StowAll(rig);
            station.State.TelekineticAngle = 0;
            void Place(Part type, int x, int y, int turns, int grade)
            {
                if (!build.Reserve.Any(p => p.Kind == type)) build.Grant(type);
                build.Reserve.First(p => p.Kind == type).Level = grade;
                Assert.That(rig.Place(type, new Vector2Int(x,y), turns), Is.True, label + build.Message);
                var item = build.At(new Vector2Int(x,y));
                Assert.That(item.Level, Is.EqualTo(grade));
                item.ShotRemaining = 60;
            }
            Place(Part.Pistol, 1, 0, 0, 1);
            if (kind == Part.Link) Place(Part.Pistol, 2, 0, 0, 1);
            if (count > 0) Place(kind, 1, 1, kind is Part.Chain or Part.Echo or Part.RIC ? 0 : 1, level);
            if (count > 1) Place(kind, 1, -1, 1, level);
            foreach (var mod in build.Items.Where(i => i.IsModule))
                Assert.That(rig.LinkedWeapons(mod), Is.EqualTo(kind == Part.Link ? 2 : 1), label);
            station.Interaction.CloseConstructor();
            station.TestRigAimWorld = start + Vector2.right * 7;
            ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
            yield return Frames(3);
            int size = kind switch { Part.Pierce or Part.RIC => 7, Part.Splash or Part.Chain => 5, _ => 1 };
            Vector2 Offset(int i) => kind switch
            {
                Part.Pierce => new Vector2(3.6f + .86f * i, 0),
                Part.RIC => new Vector2(4.5f + i / 3, i % 3 == 0 ? 0 : i % 3 == 1 ? .95f : -.95f),
                Part.Splash or Part.Chain => new Vector2(5 + (i + 1) / 2 * .7f, i == 0 ? 0 : i % 2 == 1 ? .76f : -.76f),
                _ => new Vector2(7, 0)
            };
            var pack = Enumerable.Range(0, size).Select(i => Pursuer(start + Offset(i))).ToArray();
            yield return Frames(8 * fps / 30);
            float Distance() => Vector2.Distance(start, pack[0].transform.position);
            float initial = Distance();
            Assert.That(initial, Is.LessThan(Offset(0).x - .04f), label + " target must advance");
            int hits = 0;
            for (int i = 0; i < size; i++)
            {
                pack[i].SetRuntimeMaxHealth(i == 0 && kind == Part.Chain ? 8 : hp);
                pack[i].HitFeedback += (_, _, _) => hits++;
            }
            int shots = rig.ShotsFired;
            var guns = build.Items.Where(i => i.IsWeapon).ToArray();
            foreach (var gun in guns) gun.ShotRemaining = 0;
            int frames = kind switch { Part.FR => 90, Part.Echo => 84, Part.Slow or Part.Knock or Part.Pistol => 54, _ => 36 };
            frames *= fps / 30;
            for (int frame = 0; frame < frames; frame++)
            {
                yield return null;
                if (kind != Part.FR && rig.ShotsFired > shots)
                    foreach (var gun in guns) gun.ShotRemaining = 60;
            }
            int kills = pack.Count(e => e == null || e.IsDead);
            float loss = (kind == Part.Chain ? 8 + (size - 1) * hp : size * hp)
                - pack.Sum(e => e == null || e.IsDead ? 0f : e.CurrentHealth);
            float advance = kills == 0 ? initial - Distance() : 0;
            string row = FormattableString.Invariant($"{label},{frames},{rig.ShotsFired - shots},{hits},{kills},{loss:F2},{advance:F3}");
            Debug.Log("[Module42] " + row);
            rows.Add(row);
            Assert.That(hits, Is.Positive, label);
            foreach (var enemy in pack) if (enemy != null) Object.Destroy(enemy.gameObject);
            yield return null;
        }
        File.WriteAllLines(Output + $"/moving-modules-{fps}.csv", rows);
    }

    [UnityTest, Timeout(300000)]
    public IEnumerator CaptureMergeReel()
    {
        if (!Environment.GetCommandLineArgs().Contains("-subject42Reel")) Assert.Ignore("Manual Game View capture");
        OpenStartScreen();
        PlayerPrefs.SetString(PermanentGridProgression.SaveKey, new string('1', PermanentGridProgression.DefaultMask.Length));
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(RecordMergeReel);
    }

    private static IEnumerator RecordMergeReel(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var build = rig.Build;
        string folder = "Artifacts/GeneratedQA/Reel-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(folder);
        Debug.Log("[Reel42] " + folder);
        Time.captureFramerate = 24;
        var hud = Object.FindFirstObjectByType<HUDManager>();
        hud.DebugSetHudVisible(false);
        hud.SetTacticalMapVisible(false);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        StowAll(rig);
        TelekineticItem Mount(Part kind, int x, int y, int turns, int level)
        {
            if (!build.Reserve.Any(p => p.Kind == kind)) build.Grant(kind);
            build.Reserve.First(p => p.Kind == kind).Level = level;
            Assert.That(rig.Place(kind, new Vector2Int(x, y), turns), Is.True);
            return build.Items.Last();
        }
        var keep = Mount(Part.Shotgun, 1, 0, 1, 2);
        var donor = Mount(Part.Shotgun, 1, 1, 1, 2);
        Mount(Part.Pistol, 0, 1, 0, 1);
        Mount(Part.Pistol, 0, -1, 0, 1);
        Mount(Part.FR, 1, -1, 0, 1);
        station.Interaction.CloseConstructor();
        EnemyDebugAiFreeze.SetFrozen(false);
        Vector2 start = station.Owner.Transform.position;
        station.TestRigAimWorld = start + Vector2.right * 5;
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        movement.MovementIntent = () => Vector2.zero;
        yield return Frames(48);
        var enemies = new List<EnemyHealth>();
        void Wave(float angle)
        {
            for (int i = 0; i < 10; i++)
            {
                float a = angle + (i - 5) * .28f;
                enemies.Add(Pursuer(start + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (5.8f + i % 3 * .65f)));
            }
        }
        int frame = 0;
        IEnumerator Film(int n, bool fight = true)
        {
            for (int i = 0; i < n; i++)
            {
                if (fight)
                {
                    start = station.Owner.Transform.position;
                    Vector2 direction = new Vector2(.13f, Mathf.Cos(i * .067f));
                    movement.MovementIntent = () => direction;
                    if (i % 54 == 0) Wave(Mathf.Sin(frame * .04f) * .8f);
                    var target = enemies.Where(e => e != null && !e.IsDead)
                        .OrderBy(e => ((Vector2)e.transform.position - start).sqrMagnitude).FirstOrDefault();
                    if (target != null) station.TestRigAimWorld = target.transform.position;
                }
                ScreenCapture.CaptureScreenshot($"{folder}/{frame++:D4}.png");
                yield return null;
            }
        }
        yield return Film(120);
        movement.MovementIntent = () => Vector2.zero;
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        yield return Film(18, false);
        Vector2 Cell(TelekineticItem item) => ((Rect)typeof(TelekineticRig).GetMethod("CellRect", Hidden)
            .Invoke(rig, new object[] { item.Position })).center;
        Vector2 a = Cell(donor), b = Cell(keep);
        typeof(TelekineticRig).GetMethod("BeginHold", Hidden).Invoke(rig, new object[] { donor, donor.Position, false, a });
        typeof(TelekineticRig).GetField("moving", Hidden).SetValue(rig, true);
        for (int i = 0; i < 24; i++)
        {
            typeof(TelekineticRig).GetField("heldPointer", Hidden).SetValue(rig, Vector2.Lerp(a, b, (i + 1) / 24f));
            yield return Film(1, false);
        }
        typeof(TelekineticRig).GetMethod("FinishHold", Hidden).Invoke(rig, new object[] { b, keep.Position, true });
        yield return Film(42, false);
        typeof(TelekineticRig).GetMethod("ResolveWeaponMerge", Hidden).Invoke(rig, new object[] { true });
        Assert.That(keep.Level, Is.EqualTo(3));
        yield return Film(12, false);
        station.Interaction.CloseConstructor();
        yield return Film(192);
        yield return Frames(5);
        Assert.That(Directory.GetFiles(folder, "*.png").Length, Is.EqualTo(frame));
    }

    private static IEnumerator CheckWeaponRoles(CharacterSpawner player)
    {
        yield return CompareWeapons(player.Station);
        yield return CheckShotgunOpening(player.Station);
        yield return CheckDisk(player);
    }

    private static IEnumerator RunWeaponScenario(Func<CharacterSpawner, IEnumerator> scenario)
    {
        yield return SelectVika();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        MoveToNeutral(player.Station);
        float previousStep = Time.captureDeltaTime;
        EnemyDebugAiFreeze.SetFrozen(true);
        try
        {
            Time.captureFramerate = 60;
            yield return scenario(player);
        }
        finally
        {
            EnemyDebugAiFreeze.SetFrozen(false);
            Time.captureDeltaTime = previousStep;
        }
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator ModuleSynergiesInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckModules);
    }

    private static IEnumerator CheckModules(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var manager = UpgradeManager.Instance;
        bool LinkOffered() => manager.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Any(card => card.RewardKind == OrbitalRewardKind.RigLink);
        Assert.That(LinkOffered(), Is.False);
        yield return Grant(station, OrbitalRewardKind.Pistol);
        Assert.That(LinkOffered(), Is.True);
        Assert.That(manager.DebugOfferCatalogueReward(OrbitalRewardKind.RigLink), Is.True);
        yield return new WaitForSecondsRealtime(.45f);
        yield return Capture("modules-link-card");
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        yield return CoreTestSupport.Await(() => station.InputOwner.IsConstructing);
        Assert.That(rig.Build.Reserve.Count(item => item.Kind == Part.Link), Is.EqualTo(1));
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(() => manager.IsRewardQueueIdle && Time.timeScale > 0);
        while (rig.Build.AvailableRadius < TelekineticBuild.Radius)
            yield return Grant(station, OrbitalRewardKind.RigExpansion);

        station.enabled = false;
        var targets = Enumerable.Range(0, 5).Select(_ => WeaponTarget()).ToArray();
        var bearer = WeaponTarget("ShieldBearer");
        yield return null;
        var setup = new ModuleScenario(station, targets);
        yield return setup.CheckLinks(bearer);
        yield return setup.CheckProjectiles(player);
        yield return setup.CheckContact();
        yield return setup.CheckArea();
        yield return setup.CheckAutomaticFire();
    }

    // Step the production station explicitly so tests can separate hits within the same frame.
    private sealed class ModuleScenario
    {
        private readonly OrbitalStationRuntime station;
        private readonly TelekineticRig rig;
        private readonly EnemyHealth[] row;
        private readonly Vector2 origin;

        public ModuleScenario(OrbitalStationRuntime station, EnemyHealth[] targets)
        {
            this.station = station;
            rig = station.Rig;
            row = targets;
            origin = rig.Construction.position;
            for (int i = 0; i < row.Length; i++) Place(row[i], i * 2, 10);
        }

        private void Place(EnemyHealth enemy, float x, float y = 0, float health = 100)
        {
            enemy.SetRuntimeMaxHealth(health);
            AlignEnemy(enemy, origin + new Vector2(x, y));
        }

        public void Equip(params (Part kind, int x, int y, int turns)[] parts)
        {
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            StowAll(rig);
            station.State.TelekineticAngle = 0;
            rig.AutoRotate = false;
            foreach (var (kind, x, y, turns) in parts)
            {
                if (!rig.Build.Reserve.Any(part => part.Kind == kind)) rig.Build.Grant(kind);
                Assert.That(rig.Place(kind, new Vector2Int(x, y), turns), Is.True, kind + " " + rig.Build.Message);
                var item = rig.Build.Items.Last();
                item.ShotRemaining = 60;
                item.Level = 1;
            }
            station.Interaction.CloseConstructor();
            rig.Tick(0, false, false, false);
        }

        private TelekineticItem Item(Part kind) => rig.Build.Items.First(part => part.Kind == kind);
        private void Step(float dt) => rig.Tick(dt, false, false, true);
        private void Fire(TelekineticItem item, float dt = .25f)
        {
            station.State.TelekineticAngle = -item.Heading;
            item.ShotRemaining = 0;
            Step(dt);
            item.ShotRemaining = 60;
        }

        public IEnumerator CheckLinks(EnemyHealth bearer)
        {
            Place(bearer, -6, 6);
            var target = row[0];
            Equip((Part.Link, 1, 0, 1), (Part.Sniper, 1, 1, 1), (Part.Pistol, 1, -1, 0));
            var sniper = Item(Part.Sniper);
            var gun = Item(Part.Pistol);
            Place(target, 4.4f);
            Fire(sniper);
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
            rig.Tick(5, false, false, false);
            yield return Capture("modules-mark");
            Step(.8f);
            yield return Capture("modules-mark-later");
            Fire(gun);
            Assert.That(target.CurrentHealth, Is.EqualTo(44), "32 + 8 + 16");
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            yield return Capture("modules-bonus");
            Place(target, 4.4f);
            Fire(gun);
            Fire(sniper);
            Assert.That(target.CurrentHealth, Is.EqualTo(56), "8 + 32 + 4");
            Place(target, 4.4f);
            Fire(gun);
            Step(1);
            Fire(gun);
            Step(.8f);
            Assert.That(rig.ActiveLinkMarks, Is.Zero, "A second hit cannot refresh its own mark");
            Place(target, 4.4f, 4);
            Place(bearer, 4.4f);
            bearer.GetComponent<EnemyDirectionalShield>().Bind(station.Owner.Transform);
            Physics2D.SyncTransforms();
            Fire(gun);
            Assert.That(bearer.CurrentHealth, Is.EqualTo(100));
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            Fire(sniper);
            Assert.That(bearer.CurrentHealth, Is.EqualTo(68));
            Fire(gun);
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1), "A blocked bullet cannot close a mark");
            Object.Destroy(bearer.gameObject);
            yield return null;
            Assert.That(rig.ActiveLinkMarks, Is.Zero);

            Equip((Part.Link, 1, 0, 1), (Part.Sniper, 1, 1, 1), (Part.Pistol, 1, -1, 0), (Part.DMG, 1, 2, 1));
            Place(target, 4.4f);
            Fire(Item(Part.Sniper));
            Fire(Item(Part.Pistol));
            Assert.That(target.CurrentHealth, Is.EqualTo(20), "48 + 8 + 24");

            Equip((Part.Pistol, 1, 0, 0), (Part.Pistol, 2, 0, 0), (Part.Link, 1, 1, 1), (Part.Link, 1, -1, 1));
            var outer = rig.Build.Items.Last(item => item.Kind == Part.Pistol);
            Item(Part.Link).Level = 3;
            Place(target, 4.4f);
            Fire(outer);
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(2));
            Fire(Item(Part.Pistol));
            Assert.That(target.CurrentHealth, Is.EqualTo(76), "Only the strongest of two matching links");
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            Fire(outer);
            target.gameObject.SetActive(false);
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            target.gameObject.SetActive(true);
            target.NotifySpawnConfigured();
            Place(target, 4.4f);
            Fire(outer);
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(2));
            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            Assert.That(rig.Remove(outer), Is.True);
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            station.Interaction.CloseConstructor();

            Equip((Part.Link, 1, 0, 1), (Part.Shotgun, 1, -1, 1), (Part.Saw, 1, 1, 0), (Part.Echo, 1, -3, 0));
            Place(target, 2.9f);
            Fire(Item(Part.Shotgun));
            Assert.That(target.CurrentHealth, Is.EqualTo(79));
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
            Step(2.01f);
            Assert.That(target.CurrentHealth, Is.EqualTo(68.5f));
            Assert.That(rig.ActiveLinkMarks, Is.Zero, "Echo cannot create a mark");
            Fire(Item(Part.Shotgun));
            station.State.TelekineticAngle = -Item(Part.Saw).Heading;
            Step(.04f);
            Assert.That(target.CurrentHealth, Is.EqualTo(31f), "Disk closes one pellet's mark");
            Place(target, 0, 10);
            Step(2.1f);
            station.enabled = true;
            yield return Frames(48);
            station.enabled = false;
        }

        public IEnumerator CheckProjectiles(CharacterSpawner player)
        {
            Equip((Part.FR, 1, 0, 0), (Part.Pistol, 2, 0, 0), (Part.Pierce, 2, 1, 0),
                (Part.RIC, 2, -1, 1), (Part.Slow, 3, 0, 0));
            var gun = Item(Part.Pistol);
            for (int i = 0; i < 3; i++) Place(row[i], 3.2f + i * 1.1f);
            Place(row[3], 3.2f, 1.2f);
            int shots = gun.Shots;
            gun.ShotRemaining = 0;
            Step(.23f);
            for (int i = 0; i < 3; i++)
            {
                Assert.That(row[i].CurrentHealth, Is.EqualTo(92), $"Pierce target {i}");
                Assert.That(rig.SlowFactor(row[i]), Is.EqualTo(.65f).Within(.001f));
            }
            Assert.That(row[3].CurrentHealth, Is.EqualTo(100));
            Step(.35f);
            Assert.That(gun.Shots - shots, Is.EqualTo(1));
            Step(.03f);
            Assert.That(gun.Shots - shots, Is.EqualTo(2), "FR I");
            gun.ShotRemaining = 60;
            Step(.4f);
            Step(.2f); // RIC casts from the last body along its new direction on the next tick.
            foreach (var target in row.Take(4))
                Assert.That(target.CurrentHealth, Is.EqualTo(84), "Each shot visits three in line before turning");
            yield return Capture("modules-row");
            station.enabled = true;
            yield return Frames(48);
            station.enabled = false;
            Place(row[3], 6, 10);
            Step(2.1f);
            Assert.That(rig.SlowFactor(row[0]), Is.EqualTo(1));

            Item(Part.Slow).Level = 3;
            Fire(gun);
            Step(1.65f);
            Item(Part.Slow).Level = 1;
            Fire(gun);
            Assert.That(rig.SlowFactor(row[0]), Is.EqualTo(.3f).Within(.001f));
            Step(.2f);
            Assert.That(rig.SlowFactor(row[0]), Is.EqualTo(.65f).Within(.001f), "SLOW I cannot extend SLOW III");
            Step(1.9f);
            Assert.That(rig.SlowFactor(row[0]), Is.EqualTo(1));

            Equip((Part.Pistol, 1, 0, 0), (Part.Pierce, 1, 1, 0), (Part.Echo, 1, -1, 1), (Part.Knock, 2, 0, 0));
            for (int i = 0; i < 3; i++) Place(row[i], 3.2f + i * 1.1f);
            int echoes = rig.EchoShots;
            Fire(Item(Part.Pistol), .35f);
            foreach (var target in row.Take(3)) Assert.That(target.CurrentHealth, Is.EqualTo(92));
            var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
            var home = body.position;
            void Move(Vector2 pos)
            {
                body.position = pos;
                body.transform.position = pos;
                Physics2D.SyncTransforms();
            }
            Move(home + Vector2.down * 3);
            station.State.TelekineticAngle = 90;
            rig.Tick(3, false, false, false);
            yield return Frames(18);
            Assert.That(row[0].transform.position.x, Is.GreaterThan(origin.x + 3.2f));
            yield return Capture("modules-echo");
            Step(1.3f);
            Assert.That(rig.EchoShots, Is.EqualTo(echoes));
            yield return Capture("modules-echo-later");
            // A new wave walks into the old lane after the hero has moved.
            for (int i = 0; i < 3; i++)
            {
                Object.Destroy(row[i].gameObject);
                row[i] = WeaponTarget();
            }
            yield return null;
            for (int i = 0; i < 3; i++) Place(row[i], 3.2f + i * 1.1f);
            Step(.71f);
            Assert.That(rig.EchoShots - echoes, Is.EqualTo(1));
            Assert.That(row.Take(3).Select(enemy => enemy.CurrentHealth), Is.EqualTo(new[] { 96f, 96f, 96f }),
                $"Echo from {origin}, now at {rig.Construction.position}, zone {rig.ActiveAnomaly}");
            yield return Frames(12);
            Assert.That(row[0].transform.position.x, Is.GreaterThan(origin.x + 3.2f));
            Step(2.1f);
            Assert.That(rig.EchoShots - echoes, Is.EqualTo(1));
            Move(home);
            yield return Frames(15);
            // The same three targets can re-enter the lane. Each ECHO uses its own hit set.
            for (int i = 0; i < 3; i++) Place(row[i], 3.2f + i * 1.1f);
            Fire(Item(Part.Pistol), .35f);
            yield return Frames(20);
            for (int i = 0; i < 3; i++) AlignEnemy(row[i], origin + Vector2.right * (3.2f + i * 1.1f));
            Step(2.01f);
            Assert.That(row.Take(3).Select(enemy => enemy.CurrentHealth), Is.EqualTo(new[] { 88f, 88f, 88f }));
            yield return Frames(18);
        }

        public IEnumerator CheckContact()
        {
            Equip((Part.Saw, 1, 0, 0), (Part.Slow, 1, -1, 0), (Part.Knock, 0, 1, 0));
            var blade = rig.Construction.GetComponentsInChildren<OrbitalModuleView>().Single().transform.parent;
            var target = row[0];
            target.SetRuntimeMaxHealth(100);
            // The inner edge must still push away from the player.
            AlignEnemy(target, blade.position - Vector3.right * .45f);
            var position = target.transform.position;
            Step(.02f);
            Assert.That(target.CurrentHealth, Is.EqualTo(87));
            Assert.That(rig.SlowFactor(target), Is.EqualTo(.65f).Within(.001f));
            yield return Frames(12);
            Assert.That(target.transform.position.x, Is.GreaterThan(position.x));
            Place(target, 0, 10);
            Step(2.2f);
        }

        public IEnumerator CheckArea()
        {
            Equip((Part.Shotgun, 1, 0, 1), (Part.Splash, 1, -1, 1), (Part.Chain, 2, 1, 0),
                (Part.DMG, 3, 0, 1), (Part.Echo, 1, 1, 3));
            var gun = Item(Part.Shotgun);
            for (int i = 2; i < row.Length; i++) Place(row[i], i * 2, 10);
            Place(row[0], 2.65f);
            Place(row[1], 2.65f, 1, 3);
            int bursts = rig.SplashBursts;
            int jumps = rig.ChainJumps;
            Fire(gun);
            Assert.That(row[1].IsDead, Is.True);
            yield return Frames(15);
            Assert.That(rig.ChainJumps, Is.EqualTo(jumps), "Splash kill is indirect");
            Assert.That(rig.SplashBursts - bursts, Is.EqualTo(1));
            Place(row[0], 0, 10);
            Step(2.1f);
            row[1] = WeaponTarget();
            yield return null;
            Place(row[0], 2.65f, 0, 30);
            Place(row[1], 2.65f, 1, 9);
            for (int i = 2; i < row.Length; i++) Place(row[i], 2.65f, 2 * i - 1, 6);
            Fire(gun);
            Assert.That(row[0].IsDead, Is.True);
            Assert.That(row[1].CurrentHealth, Is.EqualTo(5.85f).Within(.001f));
            Assert.That(rig.SplashBursts - bursts, Is.EqualTo(2));
            yield return Frames(35);
            Assert.That(rig.ChainJumps - jumps, Is.EqualTo(3));
            Assert.That(row[4].CurrentHealth, Is.EqualTo(6));

            row[0] = WeaponTarget();
            row[1] = WeaponTarget();
            yield return null;
            Place(row[0], 2.65f, 0, 15);
            Place(row[1], 2.65f, 1, 4);
            Step(2.01f);
            Assert.That(rig.SplashBursts - bursts, Is.EqualTo(3), "Echo gets its own splash");
            yield return Frames(15);
            Assert.That(rig.ChainJumps - jumps, Is.EqualTo(4), "Echo gets its own chain");
        }

        public IEnumerator CheckAutomaticFire()
        {
            // Resume the station's regular Update, with both guns on a single firing line.
            Equip((Part.Pistol, 1, 0, 0), (Part.Link, 2, 0, 1), (Part.Pistol, 4, 0, 0));
            var target = row[4];
            Place(target, 6);
            foreach (var item in rig.Build.Items) item.ShotRemaining = 0;
            station.enabled = true;
            yield return Frames(9);
            Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
            Assert.That(target.CurrentHealth, Is.EqualTo(92));
            yield return Frames(15);
            Assert.That(rig.ActiveLinkMarks, Is.Zero);
            Assert.That(target.CurrentHealth, Is.EqualTo(80));
            yield return Capture("modules-auto", 1600, 900, 1);
        }
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator FourWeaponCardsInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return SelectVika();
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
            && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.SelectInitialRouteNode();
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        yield return ChooseSawCard(player.Station);
    }

    private static IEnumerator ChooseSawCard(OrbitalStationRuntime station)
    {
        var manager = UpgradeManager.Instance;
        var localization = LocalizationService.EnsureExists();
        var original = localization.CurrentLanguage;
        var build = station.Rig.Build;
        int installed = build.Items.Count;
        int stock = build.Reserve.Count;
        try
        {
            foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                localization.SetLanguage(language);
                foreach (var kind in new[] { OrbitalRewardKind.Pistol, OrbitalRewardKind.Shotgun,
                             OrbitalRewardKind.Sniper, OrbitalRewardKind.Saw })
                {
                    Assert.That(manager.DebugRewardCatalogue.Count(r => r.RewardKind == kind), Is.EqualTo(1));
                    Assert.That(manager.DebugOfferCatalogueReward(kind), Is.True, manager.DebugRewardUnavailableReason(kind));
                    yield return new WaitForSecondsRealtime(.45f);
                    var card = manager.DebugCardTemplate;
                    var text = (TMPro.TMP_Text)typeof(UpgradeCardView).GetField("descriptionText", Hidden).GetValue(card);
                    var part = OrbitalRewardProvider.GetRigPart(kind).Value;
                    string description = localization.Get("reward.rig.card." + part);
                    if (part == TelekineticPart.Shotgun) description = string.Format(description, station.Rig.Shotgun.Pellets);
                    Assert.That(card.gameObject.activeInHierarchy && text.isActiveAndEnabled, Is.True);
                    Assert.That(text.text, Is.EqualTo(description).And.Not.Contain("reward."));
                    Assert.That(text.isTextOverflowing, Is.False, $"{kind} in {language}");
                    Assert.That(station.InputOwner.IsConstructing, Is.False);
                    if (kind == OrbitalRewardKind.Saw || kind == OrbitalRewardKind.Shotgun)
                        yield return Capture("weapon-card-" + kind + "-" + language);
                    if (kind == OrbitalRewardKind.Saw && language == GameLanguage.English)
                    {
                        var button = (UnityEngine.UI.Button)typeof(UpgradeCardView).GetField("button", Hidden).GetValue(card);
                        Assert.That(button.interactable, Is.True);
                        button.onClick.Invoke();
                        yield return CoreTestSupport.Await(() => station.InputOwner.IsConstructing);
                        Assert.That(build.Reserve.Count, Is.EqualTo(stock + 1));
                        Assert.That(build.Reserve.Last().Kind, Is.EqualTo(TelekineticPart.Saw));
                        station.Interaction.CloseConstructor();
                    }
                    else
                    {
                        Assert.That(manager.DebugCancelCatalogueReward(), Is.True);
                        Assert.That(build.Reserve.Count, Is.EqualTo(stock));
                    }
                    yield return CoreTestSupport.Await(() => manager.IsRewardQueueIdle);
                    Assert.That(build.Items.Count, Is.EqualTo(installed));
                }
            }
        }
        finally { localization.SetLanguage(original); }
    }

    private static EnemyHealth WeaponTarget(string prefab = "p_Enemy_classic_start")
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/Enemies/" + prefab + ".prefab");
        var enemy = Object.Instantiate(source).GetComponent<EnemyHealth>();
        enemy.NotifySpawnConfigured();
        return enemy;
    }

    private static void AlignEnemy(EnemyHealth enemy, Vector2 center)
    {
        var capsule = enemy.GetComponent<CapsuleCollider2D>();
        Vector2 root = center - (Vector2)enemy.transform.TransformVector(capsule.offset);
        enemy.transform.position = root;
        enemy.GetComponent<Rigidbody2D>().position = root;
        Physics2D.SyncTransforms();
    }

    private static Transform EquipAlone(OrbitalStationRuntime station, TelekineticPart kind)
    {
        var rig = station.Rig;
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        StowAll(rig);
        station.State.TelekineticAngle = 0;
        rig.AutoRotate = false;
        int turns = kind is TelekineticPart.Shotgun or TelekineticPart.Sniper ? 1 : 0;
        Assert.That(rig.Place(kind, Vector2Int.right, turns), Is.True, rig.Build.Message);
        var weapon = rig.Build.Items.Single();
        weapon.ShotRemaining = 0;
        station.Interaction.CloseConstructor();
        rig.Tick(0, false, false, false);
        // A stowed view is inactive but still present by name until the end of the frame.
        return rig.Construction.GetComponentsInChildren<OrbitalModuleView>().Single().transform.parent;
    }

    private static IEnumerator CompareWeapons(OrbitalStationRuntime station)
    {
        bool Offered(OrbitalRewardKind kind) => UpgradeManager.Instance.GetEligibleNormalRewards()
            .OfType<OrbitalRewardData>().Any(card => card.RewardKind == kind);
        Assert.That(Offered(OrbitalRewardKind.Saw), Is.True);
        Assert.That(Offered(OrbitalRewardKind.ContactDamage) || Offered(OrbitalRewardKind.ContactSize), Is.False);
        yield return Grant(station, OrbitalRewardKind.Saw);
        Assert.That(Offered(OrbitalRewardKind.ContactDamage) && Offered(OrbitalRewardKind.ContactSize), Is.True);
        yield return Grant(station, OrbitalRewardKind.Shotgun);
        yield return Grant(station, OrbitalRewardKind.Sniper);

        // Drive the actual production adapter in fixed increments, leaving physics live for knockback.
        station.enabled = false;
        var rig = station.Rig;
        void Tick(float seconds) => rig.Tick(seconds, false, false, true);
        var gun = EquipAlone(station, TelekineticPart.Pistol);
        var starter = WeaponTarget();
        // Keep the lethal hit, but don't let a random XP pickup pause the subsequent range comparisons.
        starter.gameObject.AddComponent<LabEnemyDummy>().Invulnerable = false;
        yield return null;
        AlignEnemy(starter, gun.position + gun.right * 2f);
        Assert.That(Vector3.Dot(gun.right, Vector3.right), Is.GreaterThan(.999f));
        Assert.That(starter.CurrentHealth, Is.EqualTo(8f));
        Tick(.15f);
        Assert.That(starter.IsDead, Is.True,
            $"One GUN shot at {gun.position} should kill the starter at {starter.transform.position}. HP {starter.CurrentHealth}, clock {rig.Build.Items.Single().ShotRemaining}");
        yield return null;

        var target = WeaponTarget();
        var bearer = WeaponTarget("ShieldBearer");
        var shield = bearer.GetComponent<EnemyDirectionalShield>();
        yield return null;
        target.SetRuntimeMaxHealth(1000);
        bearer.SetRuntimeMaxHealth(1000);
        int hits = 0;
        target.HitFeedback += (_, _, _) => hits++;
        foreach (var kind in new[] { TelekineticPart.Pistol, TelekineticPart.Shotgun, TelekineticPart.Sniper })
        {
            var mount = EquipAlone(station, kind);
            var weapon = rig.Build.Items.Single();
            var profile = rig.Settings(weapon);
            Vector2 origin = mount.position + mount.right * .3f;
            AlignEnemy(bearer, origin + Vector2.up * 4);
            foreach (float distance in new[] { .8f, 3.6f })
            {
                AlignEnemy(target, origin + Vector2.right * distance);
                var start = target.transform.position;
                float before = target.CurrentHealth;
                hits = 0;
                weapon.ShotRemaining = 0;
                Tick(.01f);
                Assert.That(mount.GetChild(0).localPosition.x, Is.EqualTo(-profile.Recoil).Within(.001f));
                if (kind == TelekineticPart.Shotgun && distance > 1)
                {
                    Tick(.12f);
                    yield return Capture("weapon-spread", 1600, 900, 0);
                }
                Tick(.37f);
                int expected = kind == TelekineticPart.Shotgun && distance < 1 ? 3 : 1;
                float damage = before - target.CurrentHealth;
                Debug.Log($"[Weapons] {kind} {distance} m, {hits} hits, {damage} damage, {damage / profile.FireInterval:F2}/s");
                Assert.That(hits, Is.EqualTo(expected), $"{kind} at {distance} m");
                Assert.That(damage, Is.EqualTo(expected * profile.Damage).Within(.001f));
                if (kind == TelekineticPart.Shotgun)
                {
                    float dps = damage / profile.FireInterval;
                    foreach (var other in new[] { rig.Pistol, rig.Sniper })
                    {
                        float baseline = other.Damage / other.FireInterval;
                        if (distance < 1) Assert.That(dps, Is.GreaterThan(baseline));
                        else Assert.That(dps, Is.LessThan(baseline));
                    }
                    yield return Frames(18);
                    float push = target.transform.position.x - start.x;
                    Debug.Log($"[Weapons] Knockback displacement {push:F2} m");
                    Assert.That(push, Is.GreaterThan(.2f));
                }
                Assert.That(mount.GetChild(0).localPosition, Is.EqualTo(Vector3.zero));
            }

            if (kind == TelekineticPart.Sniper)
            {
                // Let the last range comparison's numbers and hit flashes disappear before
                // showing the second enemy, whose health must not change in this shot.
                weapon.ShotRemaining = 30;
                station.enabled = true;
                yield return Frames(60);
                station.enabled = false;
            }
            AlignEnemy(bearer, origin + Vector2.right * 2);
            AlignEnemy(target, origin + Vector2.right * 3.5f);
            shield.Bind(station.Owner.Transform);
            Physics2D.SyncTransforms();
            int blocks = shield.Blocks;
            float hp = bearer.CurrentHealth, behind = target.CurrentHealth;
            weapon.ShotRemaining = 0;
            Tick(.5f);
            Assert.That(target.CurrentHealth, Is.EqualTo(behind), "No row penetration without PIERCE");
            if (kind == TelekineticPart.Sniper)
            {
                Assert.That(hp - bearer.CurrentHealth, Is.EqualTo(32f));
                Assert.That(shield.Blocks, Is.EqualTo(blocks));
                yield return Capture("weapon-shield", 1600, 900, 0);
            }
            else
            {
                Assert.That(shield.Blocks, Is.GreaterThan(blocks));
                Assert.That(bearer.CurrentHealth, Is.EqualTo(hp));
            }
        }
        Object.Destroy(target.gameObject);
        Object.Destroy(bearer.gameObject);
        yield return null;
    }

    private static IEnumerator CheckShotgunOpening(OrbitalStationRuntime station)
    {
        var mount = EquipAlone(station, TelekineticPart.Shotgun);
        var gun = station.Rig.Build.Items.Single();
        gun.ShotRemaining = 30;
        station.enabled = true;
        yield return Frames(45); // Let the previous hit markers clear in real combat time.
        var top = WeaponTarget("p_Enemy_classic");
        var bottom = WeaponTarget("p_Enemy_classic");
        Vector2 center = mount.position + mount.right * 2f;
        AlignEnemy(top, center + Vector2.up * .62f);
        AlignEnemy(bottom, center - Vector2.up * .62f);
        yield return Capture("weapon-lane-before");
        EnemyDebugAiFreeze.SetFrozen(false);
        gun.ShotRemaining = 0;
        yield return Frames(4);
        yield return Capture("weapon-lane-volley", 1600, 900, 0);
        yield return CoreTestSupport.Await(() => top.CurrentHealth < top.MaxHealth && bottom.CurrentHealth < bottom.MaxHealth);
        float Gap() => top.transform.position.y - bottom.transform.position.y;
        float Front() => Mathf.Min(top.transform.position.x, bottom.transform.position.x);
        float gap = Gap(), front = Front();
        yield return Frames(11);
        float pushed = Front();
        Debug.Log($"[Weapons] Active chase: gap {gap:F2} -> {Gap():F2} m, front moved {pushed - front:F2} m");
        Assert.That(pushed, Is.GreaterThan(front + .15f));
        Assert.That(Gap(), Is.GreaterThan(gap), "Side pellets push the group apart");
        yield return Capture("weapon-lane-open", 1600, 900, 0);
        yield return Frames(22);
        Assert.That(Front(), Is.LessThan(pushed), "Pursuit resumes during reload");
        Assert.That(gun.ShotRemaining, Is.GreaterThan(0));
        EnemyDebugAiFreeze.SetFrozen(true);
        station.enabled = false;
        Object.Destroy(top.gameObject);
        Object.Destroy(bottom.gameObject);
        yield return null;
    }

    private static IEnumerator CheckDisk(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var disk = EquipAlone(station, TelekineticPart.Saw);
        var blade = rig.Build.Items.Single();
        var first = WeaponTarget();
        var second = WeaponTarget();
        var bearer = WeaponTarget("ShieldBearer");
        var shield = bearer.GetComponent<EnemyDirectionalShield>();
        yield return null;
        first.SetRuntimeMaxHealth(100);
        second.SetRuntimeMaxHealth(100);
        bearer.SetRuntimeMaxHealth(100);
        Vector2 start = disk.position;
        AlignEnemy(first, start + Vector2.right * .7f);
        AlignEnemy(second, start + Vector2.right * 2f);
        AlignEnemy(bearer, start + Vector2.up * 4f);
        void Tick(float seconds) => rig.Tick(seconds, false, false, true);
        var cues = new List<AudioCueId>();
        AudioService.Instance.DebugCuePlayed += cues.Add;
        try { Tick(.01f); }
        finally { AudioService.Instance.DebugCuePlayed -= cues.Add; }
        Assert.That(cues.Count(cue => cue == AudioCueId.OrbitalSwordHit), Is.EqualTo(1));
        Assert.That(first.CurrentHealth, Is.EqualTo(87f), "One hit despite both capsule and circle");
        Assert.That(second.CurrentHealth, Is.EqualTo(100f));
        Tick(.3f);
        Assert.That(first.CurrentHealth, Is.EqualTo(87f));
        Tick(.03f);
        Assert.That(first.CurrentHealth, Is.EqualTo(74f));
        station.enabled = true;
        yield return Capture("weapon-inner", 1600, 900, 1);
        station.enabled = false;
        // Even a single long frame must cut the second target, without double-hitting the first.
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        Vector2 home = body.position;
        void Move(Vector2 pos)
        {
            body.position = pos;
            body.transform.position = pos;
            Physics2D.SyncTransforms();
        }
        Move(home + Vector2.right * 3.2f);
        Tick(.05f);
        Assert.That(first.CurrentHealth, Is.EqualTo(74f));
        Assert.That(second.CurrentHealth, Is.EqualTo(87f), "Swept hit between non-overlapping endpoints");
        Tick(.35f);
        rig.Tick(0, false, false, false);
        Move(home);
        AlignEnemy(first, start + Vector2.up * 3f);
        AlignEnemy(bearer, start + Vector2.right * 1.4f);
        shield.Bind(body.transform);
        Physics2D.SyncTransforms();
        Tick(.01f);
        Assert.That(second.CurrentHealth, Is.EqualTo(87f), "No swipe across a pause");
        Assert.That(shield.Blocks, Is.EqualTo(1));
        Assert.That(bearer.CurrentHealth, Is.EqualTo(100));
        Tick(.04f);
        Assert.That(shield.Blocks, Is.EqualTo(1), "Blocking spends this blade's interval");
        yield return Capture("weapon-block");
        AlignEnemy(second, start + Vector2.down * 4f);
        AlignEnemy(bearer, start + Vector2.right * 2.2f);
        shield.Bind(body.transform);
        Physics2D.SyncTransforms();
        Tick(.4f);
        Move(home + Vector2.right * 3.5f);
        Tick(.1f);
        Assert.That(shield.Blocks, Is.EqualTo(2), "The plate is reached first on a frontal sweep");
        Assert.That(bearer.CurrentHealth, Is.EqualTo(100));
        rig.Tick(0, false, false, false);
        Move(home);
        Object.Destroy(bearer.gameObject);

        // Extend the same blade by a single FR. One old target is now inside the unprotected gap.
        yield return Grant(station, OrbitalRewardKind.FireRateLink);
        yield return Grant(station, OrbitalRewardKind.RigExpansion);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Remove(blade), Is.True);
        Assert.That(rig.Place(TelekineticPart.FR, Vector2Int.right), Is.True);
        Assert.That(rig.Place(TelekineticPart.Saw, new Vector2Int(2, 0)), Is.True);
        Assert.That(rig.Build.Items.Single(item => item.IsWeapon), Is.SameAs(blade));
        yield return Capture("weapon-extended-grid");
        station.Interaction.CloseConstructor();
        disk = rig.Construction.Find(TelekineticBuild.Label(blade.Kind) + " #" + blade.Id);
        AlignEnemy(first, start);
        AlignEnemy(second, disk.position);
        Tick(.4f);
        Assert.That(first.CurrentHealth, Is.EqualTo(74f));
        Assert.That(second.CurrentHealth, Is.EqualTo(74f));
        Tick(rig.Saw.ContactHitInterval / rig.RateFactor(blade) + .002f);
        Assert.That(second.CurrentHealth, Is.EqualTo(61f), "FR accelerates repeat contact");
        yield return Capture("weapon-outer");
        // A fast turn sweeps the outer arc without hitting the empty gap on its chord.
        Vector2 arm = disk.position - rig.Construction.position;
        Vector2 tip = (Vector2)rig.Construction.position + (Vector2)(Quaternion.Euler(0, 0, 60f) * arm);
        AlignEnemy(first, tip);
        AlignEnemy(second, (tip + (Vector2)rig.Construction.position) / 2);
        station.State.TelekineticAngle = 120f;
        Tick(.4f);
        Assert.That(first.CurrentHealth, Is.EqualTo(61f), "Enemy on the outside of the arc");
        Assert.That(second.CurrentHealth, Is.EqualTo(61f), "Empty chord is safe");
        station.State.TelekineticAngle = 0;
        rig.Tick(0, false, false, false);
        AlignEnemy(first, (Vector2)disk.position + Vector2.right * 1.55f);
        AlignEnemy(second, (Vector2)disk.position + Vector2.right * 3f);
        Tick(.4f);
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        station.enabled = true;
        movement.MovementIntent = () => Vector2.right;
        yield return Frames(2);
        var rotation = disk.GetChild(0).localRotation;
        typeof(CharacterMovement2D).GetMethod("TryStartDash", Hidden).Invoke(movement, null);
        movement.MovementIntent = () => Vector2.zero;
        yield return Frames(3);
        Assert.That(Quaternion.Angle(rotation, disk.GetChild(0).localRotation), Is.GreaterThan(5f));
        yield return Capture("weapon-dash", 1600, 900, 0);
        yield return Frames(7);
        Assert.That(body.position.x - home.x, Is.GreaterThan(2.5f));
        Assert.That(first.CurrentHealth, Is.EqualTo(48f));
        Assert.That(second.CurrentHealth, Is.EqualTo(48f));
        yield return Capture("weapon-dash-end", 1600, 900, 0);

        // A swept ECHO stays at the contact even when the real blade is now far beyond it.
        station.enabled = false;
        yield return Grant(station, OrbitalRewardKind.RigEcho);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Place(TelekineticPart.Echo, new Vector2Int(2, -2)), Is.True, rig.Build.Message);
        station.Interaction.CloseConstructor();
        var current = body.position;
        AlignEnemy(first, disk.position + Vector3.right * 1.5f);
        AlignEnemy(second, disk.position + Vector3.up * 3);
        Tick(.4f);
        Move(current + Vector2.right * 3);
        Tick(.1f);
        Assert.That(first.CurrentHealth, Is.EqualTo(35f));
        Tick(rig.Modules.EchoDelay + .01f);
        Assert.That(first.CurrentHealth, Is.EqualTo(28.5f), "One half-strength ECHO at the original contact");
        Assert.That(rig.EchoShots, Is.EqualTo(1));
    }

    private static IEnumerator CheckCombatAnimation()
    {
        var player = Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(player.SpawnedCharacterData.Id, Is.EqualTo(CharacterId.Vika));
        var station = player.Station;
        var rig = station.Rig;
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        var body = movement.VisualRoot;
        var health = player.SpawnedPlayer.GetComponent<PlayerHealth>();
        health.DebugInvulnerable = true;
        yield return Grant(station, OrbitalRewardKind.Shotgun);
        yield return Grant(station, OrbitalRewardKind.Sniper);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        rig.AutoRotate = false;
        Assert.That(rig.Place(TelekineticPart.Sniper, Vector2Int.left, 3), Is.True, rig.Build.Message);
        Assert.That(rig.Place(TelekineticPart.Shotgun, Vector2Int.right, 1), Is.True, rig.Build.Message);
        foreach (var weapon in rig.Build.Items) weapon.ShotRemaining = 30f;
        yield return Capture("vika-build");
        station.Interaction.CloseConstructor();
        var cues = new List<AudioCueId>();
        var service = AudioService.Instance;
        service.DebugCuePlayed += cues.Add;
        float previousStep = Time.captureDeltaTime;
        try
        {
            Time.captureFramerate = 60;
            movement.MovementIntent = () => Vector2.right;
            yield return Frames(18);
            Assert.That(body.localScale.x, Is.LessThan(0));
            float height = body.localScale.y;
            var rest = body.localRotation;
            yield return Capture("vika-run");
            typeof(CharacterMovement2D).GetMethod("TryStartDash", Hidden).Invoke(movement, null);
            yield return Frames(2);
            Assert.That(Quaternion.Angle(rest, body.localRotation), Is.GreaterThan(5f));
            yield return Capture("vika-dash", 1600, 900, 0);
            movement.MovementIntent = () => Vector2.zero;
            yield return Frames(22);
            Assert.That(body.localScale.y, Is.EqualTo(height));
            Assert.That(Quaternion.Angle(rest, body.localRotation), Is.LessThan(.1f));
            cues.Clear();
            foreach (var weapon in rig.Build.Items) weapon.ShotRemaining = 0f;
            yield return Frames(2);
            var effects = rig.Construction.GetComponentsInChildren<OrbitalModuleView>();
            Assert.That(effects.Length, Is.EqualTo(3));
            foreach (var view in effects)
                Assert.That(view.Particles.Any(p => p.particleCount > 0), Is.True, view.name);
            yield return Capture("vika-volley", 1600, 900, 0);
            foreach (var cue in new[] { AudioCueId.PistolShot, AudioCueId.OrbitalImpulseFire, AudioCueId.OrbitalArcFire })
                Assert.That(cues.Count(played => played == cue), Is.EqualTo(1), cue.ToString());
            yield return Frames(14);
            Assert.That(effects.SelectMany(view => view.Particles).All(p => !p.IsAlive()), Is.True);
            yield return Capture("vika-recovery", 1600, 900, 0);
            health.DebugInvulnerable = false;
            Assert.That(health.TakeDamage(1f, Vector2.left), Is.True);
            yield return Frames(2);
            Assert.That(body.localScale.y, Is.LessThan(height));
            yield return Capture("vika-hit", 1600, 900, 0);
            yield return Frames(14);
            Assert.That(body.localScale.y, Is.EqualTo(height));
            Assert.That(Quaternion.Angle(rest, body.localRotation), Is.LessThan(.1f));
        }
        finally
        {
            service.DebugCuePlayed -= cues.Add;
            Time.captureDeltaTime = previousStep;
        }
    }

    [UnityTest, Timeout(75000)]
    public IEnumerator CleanChassisAndSniperInMvp()
    {
        PlayerPrefs.BeginSandbox(false);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        yield return CaptureProduction(cleanChassis: true);
    }

    [UnityTest, Timeout(60000)]
    public IEnumerator PassiveDamageMatchesConsecutiveHitsInMvp()
    {
        PlayerPrefs.BeginSandbox(false);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        yield return CaptureProduction(passiveDamage: true);
    }

    private static IEnumerator CaptureProduction(bool cleanChassis = false, bool passiveDamage = false)
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName && Object.FindFirstObjectByType<BunkerRunStarter>()!=null && !SceneTransitionOverlay.IsTransitioning);
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter=Object.FindFirstObjectByType<BunkerRunStarter>(); starter.StartRun(starter.transform);
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name=="MVP" && ProductionSceneComposition.Active is {IsReady:true} && !SceneTransitionOverlay.IsTransitioning);
        if (passiveDamage || Phase is "catalogue" or "weapon-icons") yield return CoreTestSupport.SelectInitialRouteNode();
        var player=Object.FindFirstObjectByType<CharacterSpawner>();
        var station=player.Station; var rig=station.Rig;
        player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable=true;
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        EnemyDebugAiFreeze.SetFrozen(true);
        MoveToNeutral(station);
        if (Phase == "weapon-icons")
        {
            yield return VerifyWeaponIcons(station);
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            yield break;
        }
        if (passiveDamage)
        {
            yield return VerifyPassiveDamage(player);
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            yield break;
        }
        if (cleanChassis)
        {
            yield return VerifyCleanChassis(station);
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            yield break;
        }
        if(Phase=="catalogue")
        {
            yield return RigCatalogueFxCheck.Run(station, name => Capture(name, 1600, 900, name == "shot-pulse" ? 0 : 4));
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            yield break;
        }
        if(Phase=="hud-minimal" || Phase=="hud-authored")
        {
            yield return Frames(12);
            yield return Capture("combat");
            if(Phase=="hud-authored") yield return VerifyAuthoredHint(station);
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            File.WriteAllText(Output+"/hud-minimal-completed.txt","Real Unity Editor Game View 1600x900; compact Tab + constructor icon, no control strip; returned to bunker.");
            yield break;
        }
        if (Phase == "columns")
        {
            yield return VerifyConstructorUi(station);
            RunEndService.Instance.ReturnToBunker();
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
            yield break;
        }
        while(rig.Build.AvailableRadius<TelekineticBuild.Radius) yield return Grant(station,OrbitalRewardKind.RigExpansion);
        foreach(string name in new[]{"compact","heavy"})
        {
            var reference=JsonUtility.FromJson<TelekineticBuild>(File.ReadAllText(Output+"/"+name+"-layout.json"));
            Assert.That(station.Interaction.OpenConstructor(),Is.True);
            StowAll(rig); station.Interaction.CloseConstructor();
            foreach(var group in reference.Items.GroupBy(c=>c.Kind))
                while(rig.Build.Reserve.Count(c=>c.Kind==group.Key)<group.Count()+1)
                {
                    var reward=Enum.GetValues(typeof(OrbitalRewardKind)).Cast<OrbitalRewardKind>().First(k=>OrbitalRewardProvider.GetRigPart(k)==group.Key);
                    yield return Grant(station,reward);
                }
            Assert.That(station.Interaction.OpenConstructor(),Is.True);
            foreach(var item in reference.Items) Assert.That(rig.Place(item.Kind,item.Position,item.QuarterTurns),Is.True,rig.Build.Message);
            Select(rig,rig.Build.Items.First(c=>c.Kind==TelekineticPart.Crit));
            yield return Capture("production-"+name);
            station.Interaction.CloseConstructor();
        }
        // Read real renderer hierarchy before screenshots; no sorting override in the fixture.
        Dump(station.Owner.Transform,"production-sorting");
        if(Phase=="after") AssertSorting(station);
        yield return Frames(20);
        yield return Capture("combat");
        float before=rig.Angle;
        rig.AdvanceRotation(.6f,true,false);
        yield return Frames(12);
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(before,rig.Angle)),Is.GreaterThan(10));
        File.WriteAllText(Output+"/"+Phase+"-rotation.txt",before+" -> "+rig.Angle);
        yield return Capture("combat-rotating");
        Dump(station.Owner.Transform,"production-sorting-combat");
        if(Phase=="after") AssertSorting(station);
        RunEndService.Instance.ReturnToBunker();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
        File.WriteAllText(Output+"/"+Phase+"-completed.txt","Real Editor Game View 1600x900; lab and MVP; reward-owned reserve and valid layouts; returned to bunker.");
    }
    private static void SetIconGameViewSize(int width, int height)
    {
        var assembly = typeof(Editor).Assembly;
        var sizesType = assembly.GetType("UnityEditor.GameViewSizes");
        var sizes = typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null);
        var group = sizesType.GetMethod("GetGroup").Invoke(sizes, new object[] { 0 });
        var type = group.GetType();
        int count = (int)type.GetMethod("GetTotalCount").Invoke(group, null), index = -1;
        for (int i = 0; i < count; i++)
        {
            var size = type.GetMethod("GetGameViewSize").Invoke(group, new object[] { i });
            if ((int)size.GetType().GetProperty("width").GetValue(size) == width &&
                (int)size.GetType().GetProperty("height").GetValue(size) == height) { index = i; break; }
        }
        if (index < 0)
        {
            var size = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize"), new object[]
                { Enum.ToObject(assembly.GetType("UnityEditor.GameViewSizeType"), 1), width, height, $"Rig icon QA {width}×{height}" });
            type.GetMethod("AddCustomSize").Invoke(group, new[] { size });
            index = count;
        }
        var view = EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
        view.GetType().GetProperty("selectedSizeIndex").SetValue(view, index);
        view.Show();
    }

    private static IEnumerator VerifyWeaponIcons(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        var pistol = rig.Build.Items.Single(item => item.Kind == TelekineticPart.Pistol);
        Assert.That(rig.Move(pistol, Vector2Int.down), Is.True);
        try
        {
            foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1600, 1000) })
            {
                SetIconGameViewSize(size.x, size.y);
                yield return Frames(5);
                foreach (int aim in new[] { 0, 2, 4, 6 })
                {
                    Assert.That(rig.TurnWeapon(pistol, aim - pistol.AimSteps), Is.True);
                    string name = $"pistol-{size.x}x{size.y}-{aim}";
                    yield return Capture(name, size.x, size.y);
                    var texture = new Texture2D(2, 2);
                    Assert.That(texture.LoadImage(File.ReadAllBytes(CapturePath(name))), Is.True);
                    try
                    {
                        float scale = Mathf.Min(size.x / 1600f, size.y / 900f);
                        Vector2 origin = new((size.x - 1600 * scale) * .5f, (size.y - 900 * scale) * .5f);
                        Vector2 center = origin + UiCell(rig, pistol.Position).center * scale;
                        int radius = Mathf.RoundToInt(14 * scale), cyanPixels = 0;
                        for (int y = -radius; y <= radius; y++)
                        for (int x = -radius; x <= radius; x++)
                        {
                            Color color = texture.GetPixel(Mathf.RoundToInt(center.x) + x, size.y - 1 - Mathf.RoundToInt(center.y) + y);
                            if (color.r < .4f && color.g > .65f && color.b > .65f) cyanPixels++;
                        }
                        Assert.That(cyanPixels, Is.GreaterThan(35 * scale * scale),
                            $"Pistol sprite must remain inside its own cell at {size}, aim {aim}");
                    }
                    finally { Object.Destroy(texture); }
                }
            }
        }
        finally { BunkerDebugTools.SetGameView1600(); station.Interaction.CloseConstructor(); }
    }

    private static IEnumerator VerifyPassiveDamage(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        yield return CoreTestSupport.Await(() => Time.timeScale > 0 && !SceneTransitionOverlay.IsTransitioning);
        var hud = Object.FindFirstObjectByType<HUDManager>();
        var pause = (PauseMenuUI)new SerializedObject(hud).FindProperty("pauseMenu").objectReferenceValue;
        Assert.That(pause, Is.Not.Null);
        Assert.That(pause.isActiveAndEnabled, Is.True);
        Assert.That(new SerializedObject(pause).FindProperty("characterSpawner").objectReferenceValue, Is.SameAs(player));
        Assert.That(new SerializedObject(UpgradeManager.Instance).FindProperty("pauseMenu").objectReferenceValue, Is.SameAs(pause));
        pause.Pause();
        Assert.That(pause.IsPaused, Is.True);
        Assert.That(Time.timeScale, Is.Zero);
        pause.Resume();
        Assert.That(Time.timeScale, Is.GreaterThan(0));

        yield return Grant(station, OrbitalRewardKind.DamageLink);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        rig.AutoRotate = false;
        var pistol = rig.Build.Items.Single(item => item.IsWeapon && item.Kind == TelekineticPart.Pistol);
        if (pistol.Position != Vector2Int.right)
            Assert.That(rig.Move(pistol, Vector2Int.right), Is.True);
        Assert.That(rig.Place(TelekineticPart.DMG, new Vector2Int(1, 1)), Is.True);
        var module = rig.Build.Items.Single(item => item.Kind == TelekineticPart.DMG);
        float TooltipDamage()
        {
            string damageLabel = LocalizationService.Instance.Get("constructor.damage").Split('{')[0];
            var tooltip = (string)typeof(TelekineticRig).GetMethod("CompactEffect", Hidden).Invoke(rig, new object[] { pistol });
            Assert.That(tooltip, Does.Not.Contain("заряд").And.Not.Contain("КД"));
            var damageLine = tooltip.Split('\n').Single(line => line.StartsWith(damageLabel, StringComparison.Ordinal));
            return float.Parse(damageLine.Substring(damageLabel.Length));
        }
        float displayedDamage = TooltipDamage();
        Assert.That(displayedDamage, Is.GreaterThan(rig.BaseDamage(pistol)));
        Assert.That(rig.DamageFactor(pistol), Is.GreaterThan(1), "DMG applies immediately on placement");
        Assert.That(rig.Construction.GetComponentsInChildren<Transform>(true).Any(node => node.name == "Independent cooldown charge"), Is.False);

        var muzzle = rig.Construction.Find(TelekineticBuild.Label(pistol.Kind) + " #" + pistol.Id);
        var targetObject = new GameObject("QA: passive DMG target") { layer = LayerMask.NameToLayer("Enemy") };
        targetObject.transform.position = muzzle.position + muzzle.right * 2f;
        targetObject.AddComponent<CircleCollider2D>().radius = .3f;
        var target = targetObject.AddComponent<EnemyHealth>();
        target.SetRuntimeMaxHealth(100f);
        var healthAfterHits = new List<float>();
        target.HitFeedback += (_, _, _) => healthAfterHits.Add(target.CurrentHealth);
        Physics2D.SyncTransforms();
        try
        {
            float before = target.CurrentHealth;
            int shots = pistol.Shots;
            station.Interaction.CloseConstructor();
            pistol.ShotRemaining = 0f;
            float hitDeadline = Time.realtimeSinceStartup + 3f;
            while (healthAfterHits.Count < 2 && Time.realtimeSinceStartup < hitDeadline) yield return null;
            pistol.ShotRemaining = 30f;
            Assert.That(pistol.Shots, Is.EqualTo(shots + 2));
            Assert.That(healthAfterHits.Count, Is.EqualTo(2));
            Assert.That(before - healthAfterHits[0], Is.EqualTo(displayedDamage).Within(.0051f));
            Assert.That(healthAfterHits[0] - healthAfterHits[1], Is.EqualTo(displayedDamage).Within(.0051f));
            yield return Capture("passive-dmg-combat");

            Assert.That(station.Interaction.OpenConstructor(), Is.True);
            Assert.That(rig.Remove(module), Is.True);
            float baseDamage = TooltipDamage();
            Assert.That(baseDamage, Is.LessThan(displayedDamage));
            station.Interaction.CloseConstructor();
            pistol.ShotRemaining = 0f;
            hitDeadline = Time.realtimeSinceStartup + 3f;
            while (healthAfterHits.Count < 3 && Time.realtimeSinceStartup < hitDeadline) yield return null;
            pistol.ShotRemaining = 30f;
            Assert.That(healthAfterHits.Count, Is.EqualTo(3));
            Assert.That(healthAfterHits[1] - healthAfterHits[2], Is.EqualTo(baseDamage).Within(.0051f));
            Debug.Log($"[MVP DMG] Tooltip {displayedDamage:0.##}, two consecutive hits: HP {before:0.##} → {healthAfterHits[0]:0.##} → {healthAfterHits[1]:0.##}. DMG removed, tooltip {baseDamage:0.##}, HP → {healthAfterHits[2]:0.##}.");
        }
        finally { Object.Destroy(targetObject); }
    }

    private static IEnumerator VerifyCleanChassis(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        Assert.That(rig.Build.Items.Concat(rig.Build.Reserve).Any(item => item.Kind == TelekineticPart.Frame), Is.False);
        Assert.That(rig.StructureView.SimpleLinks, Is.True);
        var art = rig.SniperVisual.GetComponent<OrbitalModuleView>();
        var reward = OrbitalRewardIconResolver.Resolve(OrbitalModuleKind.Sniper);
        Assert.That(reward.Sprite, Is.SameAs(art.IconSource.sprite));
        Assert.That(reward.ImageTint, Is.EqualTo(art.IconSource.color));
        Assert.That(art.Sprites.Count(layer => layer.enabled && layer != art.Halo), Is.EqualTo(2));
        var sniperIcon = OrbitalRewardIconResolver.Resolve(TelekineticPart.Sniper).Sprite;
        Assert.That(sniperIcon, Is.SameAs(rig.ItemIcons[(int)TelekineticPart.Sniper]));
        Assert.That(sniperIcon.pivot, Is.EqualTo(sniperIcon.rect.size * .5f));

        yield return Grant(station, OrbitalRewardKind.Sniper);
        yield return Grant(station, OrbitalRewardKind.Shotgun);
        yield return Grant(station, OrbitalRewardKind.DamageLink);
        yield return Grant(station, OrbitalRewardKind.FireRateLink);
        yield return Grant(station, OrbitalRewardKind.RigEnergy);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        rig.AutoRotate = false;
        yield return Capture("sniper-stock");
        Assert.That(rig.Place(TelekineticPart.Sniper, Vector2Int.left, 1), Is.False, "The second cell cannot occupy the core");
        Assert.That(rig.Place(TelekineticPart.Sniper, Vector2Int.left, 2), Is.True);
        var sniper = rig.Build.At(Vector2Int.left);
        Assert.That(sniper.CellCount, Is.EqualTo(2));
        Assert.That(rig.Build.At(new Vector2Int(-1, -1)), Is.SameAs(sniper));
        EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView")).Focus();
        Vector2 sniperPoint = UiCell(rig, sniper.Position).center;
        yield return GameViewEvent(EventType.MouseDown, sniperPoint);
        yield return GameViewEvent(EventType.MouseUp, sniperPoint);
        yield return GameViewEvent(EventType.KeyDown, sniperPoint, key: KeyCode.R);
        Assert.That(rig.Build.At(new Vector2Int(-2, 0)), Is.SameAs(sniper));
        Assert.That(rig.Build.At(new Vector2Int(-1, -1)), Is.Null);
        Assert.That(rig.Place(TelekineticPart.Shotgun, new Vector2Int(1, -1)), Is.True);
        Assert.That(rig.Place(TelekineticPart.DMG, Vector2Int.up, 1), Is.True);
        Assert.That(rig.Place(TelekineticPart.FR, new Vector2Int(-1, 1)), Is.True);
        Assert.That(rig.Place(TelekineticPart.Energy, new Vector2Int(1, 2), 3), Is.True);
        yield return Capture("clean-constructor");
        station.Interaction.CloseConstructor();

        Assert.That(rig.StructureView.EdgeCount, Is.GreaterThan(5));
        Assert.That(rig.Build.ValidateInventory(), Is.True);
        yield return Capture("clean-combat");
        rig.AdvanceRotation(.4f, true, false);
        yield return Capture("clean-combat-turned");
    }

    private static IEnumerator Grant(OrbitalStationRuntime station,OrbitalRewardKind kind)
    {
        yield return CoreTestSupport.Await(()=>UpgradeManager.Instance.IsRewardQueueIdle);
        Assert.That(UpgradeManager.Instance.DebugForceOrbitalReward(kind),Is.True,"Reward fixture: "+kind);
        Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0),Is.True);
        yield return CoreTestSupport.Await(()=>station.InputOwner.IsConstructing);
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(()=>!UpgradeManager.Instance.IsChoosingUpgrade && Time.timeScale>0);
    }
    private static void StowAll(TelekineticRig rig)
    {
        while(rig.Build.Items.Count>0)
        {
            int count=rig.Build.Items.Count;
            foreach(var item in rig.Build.Items.Reverse().ToArray()) rig.Remove(item);
            Assert.That(rig.Build.Items.Count,Is.LessThan(count),"Whole-item stowing must preserve connectivity");
        }
    }
    private static void Select(object owner,TelekineticItem item) => owner.GetType().GetField("selected",Hidden).SetValue(owner,item);
    private static IEnumerator VerifyAuthoredHint(OrbitalStationRuntime station)
    {
        var hint=Object.FindFirstObjectByType<ConstructorHudHint>(); Assert.That(hint,Is.Not.Null);
        var group=hint.GetComponent<CanvasGroup>(); var button=hint.GetComponent<UnityEngine.UI.Button>();
        Assert.That(group.alpha,Is.EqualTo(1)); Assert.That(button.interactable,Is.True);
        var rect=(RectTransform)hint.transform;
        var screen=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center));
        var pointer=new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            {position=screen,button=UnityEngine.EventSystems.PointerEventData.InputButton.Left};
        var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointer,hits);
        Assert.That(hits.Count,Is.GreaterThan(0));
        Assert.That(hits[0].gameObject.GetComponentInParent<ConstructorHudHint>(),Is.SameAs(hint),"Tab participates in the standard UI raycaster");
        Assert.That(Cursor.visible,Is.True,"MVP uses the native pointer");
        Assert.That(Cursor.lockState,Is.EqualTo(CursorLockMode.None));
        UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        Assert.That(station.InputOwner.IsConstructing,Is.True,"Standard UI click follows the same guarded entry as Tab");
        Assert.That(Time.timeScale,Is.Zero);
        yield return Frames(2); Assert.That(group.alpha,Is.Zero,"Hide with the rest of the HUD while editing");
        Assert.That(station.InputOwner.TryToggleConstructor(),Is.True);
        yield return Frames(2); Assert.That(group.alpha,Is.EqualTo(1)); Assert.That(Time.timeScale,Is.GreaterThan(0));
        var pause=(PauseMenuUI)new SerializedObject(HUDManager.Instance).FindProperty("pauseMenu").objectReferenceValue;
        Assert.That(pause.isActiveAndEnabled,Is.True);
        var escape=typeof(PauseMenuUI).GetMethod("HandleEscape",Hidden);
        escape.Invoke(pause,null); Assert.That(pause.IsPaused,Is.True);
        yield return Frames(2); Assert.That(group.alpha,Is.Zero);
        escape.Invoke(pause,null); Assert.That(pause.IsPaused,Is.False);
        yield return Frames(2); Assert.That(group.alpha,Is.EqualTo(1)); Assert.That(Time.timeScale,Is.GreaterThan(0));
    }
    private static object Ui(TelekineticRig rig,string method,params object[] args) => typeof(TelekineticRig).GetMethod(method,Hidden|BindingFlags.Static).Invoke(rig,args);
    private static Rect UiCell(TelekineticRig rig, Vector2Int p) => (Rect)Ui(rig, "CellRect", p);

    private static IEnumerator GameViewEvent(EventType type, Vector2 point, Vector2 delta = default, KeyCode key = KeyCode.None)
    {
        // Game View's own input queue accepts coordinates in game pixels, independent of Editor zoom.
        var input = new Event { type = type, button = 0, mousePosition = point, delta = delta, keyCode = key };
        EditorGUIUtility.QueueGameViewInputEvent(input);
        yield return Frames(3);
    }

    private static IEnumerator VerifyConstructorUi(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        yield return Grant(station, OrbitalRewardKind.DamageLink);
        yield return Grant(station, OrbitalRewardKind.FireRateLink);
        yield return Grant(station, OrbitalRewardKind.Shotgun);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(Cursor.visible, Is.True);
        Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None));
        yield return Capture("starter");
        yield return new WaitForSecondsRealtime(.35f);
        yield return Capture("starter-later");

        var gameView = EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView"));
        gameView.Focus();
        yield return Frames(3);
        var stock = rig.Build.Reserve.First(item => item.Kind == TelekineticPart.DMG);
        Vector2 stockRow = new(1240, 195);
        Vector2 core = UiCell(rig, Vector2Int.zero).center;
        int before = rig.Build.Items.Count;
        yield return GameViewEvent(EventType.MouseDown, stockRow);
        Assert.That(typeof(TelekineticRig).GetField("held", Hidden).GetValue(rig), Is.SameAs(stock));
        yield return GameViewEvent(EventType.MouseDrag, core);
        yield return Capture("held");
        yield return GameViewEvent(EventType.MouseUp, core);
        Assert.That(rig.Build.Reserve.Contains(stock), Is.True, "Invalid drop returns the same reward to reserve");

        yield return GameViewEvent(EventType.MouseDown, stockRow);
        yield return GameViewEvent(EventType.KeyDown, stockRow, key: KeyCode.R);
        var target = new Vector2Int(0, 1);
        Assert.That(rig.Build.CanPlace(stock.Kind, target, 1), Is.True);
        yield return GameViewEvent(EventType.MouseDrag, UiCell(rig, target).center);
        yield return Capture("preview");
        yield return GameViewEvent(EventType.MouseUp, UiCell(rig, target).center);
        Assert.That(rig.Build.Items.Count, Is.EqualTo(before + 1));
        Assert.That(rig.Build.Items.Contains(stock), Is.True);
        Assert.That(rig.Build.Reserve.Contains(stock), Is.False);
        Assert.That(stock.QuarterTurns, Is.EqualTo(1));
        yield return Capture("placed");

        var gun = rig.Build.Items.First(item => item.IsWeapon);
        var gunCell = gun.Position;
        float heading = gun.Heading;
        Vector2 gunPoint = UiCell(rig, gunCell).center;
        yield return GameViewEvent(EventType.MouseDown, gunPoint);
        yield return GameViewEvent(EventType.MouseUp, gunPoint);
        yield return GameViewEvent(EventType.ScrollWheel, gunPoint, Vector2.up);
        Assert.That(Mathf.DeltaAngle(heading, gun.Heading), Is.EqualTo(-45).Within(.01f));
        Assert.That(gun.Position, Is.EqualTo(gunCell));
        var gunView = rig.Construction.Find(TelekineticBuild.Label(gun.Kind) + " #" + gun.Id);
        Assert.That(Mathf.DeltaAngle(gun.Heading, gunView.localEulerAngles.z), Is.EqualTo(0).Within(.01f));
        Assert.That(rig.Build.ValidateInventory(), Is.True);
        yield return Capture("turned");
        Vector2 close = new(1446, 66);
        yield return GameViewEvent(EventType.MouseDown, close);
        yield return GameViewEvent(EventType.MouseUp, close);
        Assert.That(rig.Editing, Is.False);
        Assert.That(Time.timeScale, Is.GreaterThan(0));
        yield return Capture("combat");
        yield return VerifyAreaGrowth(station);
    }

    private static IEnumerator VerifyAreaGrowth(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        var shotgun = rig.Build.Reserve.Single(item => item.Kind == TelekineticPart.Shotgun);
        var target = new Vector2Int(0, 2);
        Vector2 stock = new(124, 195);
        Vector2 targetPoint = UiCell(rig, target).center;

        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Build.AvailableRadius, Is.EqualTo(2));
        yield return Capture("area-5");
        yield return GameViewEvent(EventType.MouseDown, stock);
        yield return GameViewEvent(EventType.MouseDrag, targetPoint);
        yield return Capture("area-5-overflow");
        yield return GameViewEvent(EventType.MouseUp, targetPoint);
        Assert.That(rig.Build.Reserve, Does.Contain(shotgun), "The outer cell still blocks this drop");
        station.Interaction.CloseConstructor();

        yield return Grant(station, OrbitalRewardKind.RigExpansion);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Build.AvailableRadius, Is.EqualTo(3));
        yield return Capture("area-7-reveal");
        yield return new WaitForSecondsRealtime(.4f);
        yield return Capture("area-7");
        targetPoint = UiCell(rig, target).center;
        yield return GameViewEvent(EventType.MouseDown, stock);
        yield return GameViewEvent(EventType.MouseDrag, targetPoint);
        yield return Capture("area-7-valid");
        yield return GameViewEvent(EventType.MouseUp, targetPoint);
        Assert.That(rig.Build.At(target + Vector2Int.up), Is.SameAs(shotgun), "The same drop fits after expansion");
        station.Interaction.CloseConstructor();

        yield return Grant(station, OrbitalRewardKind.RigExpansion);
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        Assert.That(rig.Build.AvailableRadius, Is.EqualTo(TelekineticBuild.Radius));
        yield return new WaitForSecondsRealtime(.4f);
        yield return Capture("area-9");
        targetPoint = UiCell(rig, target).center;
        Vector2 edge = UiCell(rig, new Vector2Int(0, 4)).center;
        yield return GameViewEvent(EventType.MouseDown, targetPoint);
        yield return GameViewEvent(EventType.MouseDrag, edge);
        yield return Capture("area-9-overflow");
        yield return GameViewEvent(EventType.MouseUp, edge);
        Assert.That(shotgun.Position, Is.EqualTo(target), "The footprint cannot grow past the maximum radius");

        Vector2 modulePoint = UiCell(rig, Vector2Int.up).center;
        Vector2 moduleHeader = new(1240, 143);
        Vector2 weaponHeader = new(108, 143);
        var support = rig.Build.At(Vector2Int.up);

        yield return GameViewEvent(EventType.MouseDown, modulePoint);
        yield return GameViewEvent(EventType.MouseDrag, moduleHeader);
        yield return Capture("stock-blocked");
        yield return GameViewEvent(EventType.MouseUp, moduleHeader);
        Assert.That(rig.Build.At(Vector2Int.up), Is.SameAs(support), "Removing the support would disconnect the shotgun");

        yield return GameViewEvent(EventType.MouseDown, targetPoint);
        yield return GameViewEvent(EventType.MouseUp, targetPoint);
        yield return Capture("component-selected");
        yield return GameViewEvent(EventType.MouseDown, targetPoint);
        yield return GameViewEvent(EventType.MouseDrag, moduleHeader);
        yield return GameViewEvent(EventType.MouseUp, moduleHeader);
        Assert.That(rig.Build.At(target), Is.SameAs(shotgun), "Weapons return to the weapon panel");

        yield return GameViewEvent(EventType.MouseDown, targetPoint);
        yield return GameViewEvent(EventType.MouseDrag, weaponHeader);
        yield return Capture("stock-weapon-target");
        yield return GameViewEvent(EventType.MouseUp, weaponHeader);
        Assert.That(rig.Build.Reserve, Does.Contain(shotgun), "The weapon panel header also accepts drops");

        yield return GameViewEvent(EventType.MouseDown, modulePoint);
        yield return GameViewEvent(EventType.MouseDrag, moduleHeader);
        yield return Capture("stock-module-target");
        yield return GameViewEvent(EventType.MouseUp, moduleHeader);
        Assert.That(rig.Build.Reserve, Does.Contain(support), "The module panel header also accepts drops");
        Assert.That(rig.Build.ValidateInventory(), Is.True);
        station.Interaction.CloseConstructor();
    }

    private static void AssertSorting(OrbitalStationRuntime station)
    {
        var rig=station.Rig; var root=rig.Construction.GetComponent<SortingGroup>();
        var playerGroup=station.Owner.Transform.GetComponent<SortingGroup>();
        Assert.That(root,Is.Not.Null); Assert.That(root.sortAtRoot,Is.False);
        Assert.That(playerGroup.sortingLayerName,Is.EqualTo("Player"));
        Assert.That(playerGroup.sortingOrder,Is.Zero,"Keep the authored global player order");
        var body=station.Owner.Transform.GetComponent<CharacterMovement2D>().VisualRoot.GetComponentsInChildren<SpriteRenderer>().First(r=>r.enabled);
        Assert.That(root.sortingLayerID,Is.EqualTo(body.sortingLayerID));
        foreach(var renderer in station.Owner.Transform.GetComponentsInChildren<SpriteRenderer>().Where(r=>r.enabled &&
            !r.transform.IsChildOf(station.transform) && r.sortingLayerID==root.sortingLayerID && r.GetComponentInParent<SortingGroup>()==playerGroup))
            Assert.That(root.sortingOrder,Is.LessThan(renderer.sortingOrder),"Rig below character/shadow: "+renderer.name);
        var chassis=rig.Construction.Cast<Transform>().First(t=>t.name=="Telekinetic chassis / visual only").GetComponent<SortingGroup>();
        Assert.That(chassis.sortingLayerID,Is.EqualTo(root.sortingLayerID)); Assert.That(chassis.sortingOrder,Is.Zero);
        foreach(var item in rig.Build.Items)
        {
            var view=rig.Construction.Find(TelekineticBuild.Label(item.Kind)+" #"+item.Id);
            Assert.That(view.localPosition.z,Is.Zero);
            if(item.IsWeapon)
            {
                var group=view.GetComponent<SortingGroup>(); Assert.That(group,Is.Not.Null);
                Assert.That(group.sortingLayerID,Is.EqualTo(root.sortingLayerID)); Assert.That(group.sortingOrder,Is.EqualTo(3));
                foreach(var nested in view.GetComponentsInChildren<SortingGroup>(true)) Assert.That(nested.sortAtRoot,Is.False,nested.name);
            }
            else
            {
                var icon=view.Find("Pixel node").GetComponent<SpriteRenderer>();
                Assert.That(icon.sortingLayerID,Is.EqualTo(root.sortingLayerID)); Assert.That(icon.sortingOrder,Is.EqualTo(1));
                Assert.That(view.Find("Independent cooldown charge"), Is.Null);
            }
        }
    }
    private static IEnumerator Capture(string name) => Capture(name, 1600, 900);
    private static IEnumerator Capture(string name, int width, int height, int settleFrames = 4)
    {
        yield return Frames(settleFrames);
        // A Game View focus change during a multi-scene run can switch back to Free Aspect.
        if (width == 1600 && height == 900 && (Screen.width != width || Screen.height != height))
        {
            BunkerDebugTools.SetGameView1600();
            var view = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            view.Focus();
            view.Repaint();
            yield return CoreTestSupport.Await(() => Screen.width == width && Screen.height == height);
            yield return Frames(settleFrames);
        }
        Assert.That(Screen.width,Is.EqualTo(width)); Assert.That(Screen.height,Is.EqualTo(height));
        string path=CapturePath(name); if(File.Exists(path)) File.Delete(path);
        ScreenCapture.CaptureScreenshot(path);
        yield return CoreTestSupport.Await(()=>File.Exists(path) && new FileInfo(path).Length>1000);
        var png=new Texture2D(2,2); Assert.That(png.LoadImage(File.ReadAllBytes(path)),Is.True);
        Assert.That(png.width,Is.EqualTo(width)); Assert.That(png.height,Is.EqualTo(height)); Object.Destroy(png);
    }
    private static IEnumerator Frames(int count) { for(int i=0;i<count;i++) yield return null; }
    private static void MoveToNeutral(OrbitalStationRuntime station)
    {
        var bounds=GameplayAreaService.Instance.PlayableArea.bounds;
        for(int y=2;y<18;y++) for(int x=2;x<18;x++)
        {
            var point=new Vector2(Mathf.Lerp(bounds.min.x,bounds.max.x,x/20f),Mathf.Lerp(bounds.min.y,bounds.max.y,y/20f));
            if(LevelAnomalyController.Instance.FindOrbitZone(point)!=null) continue;
            station.Owner.Transform.position=point;
            if(station.Owner.Transform.TryGetComponent<Rigidbody2D>(out var body)){body.position=point;body.linearVelocity=Vector2.zero;}
            Physics2D.SyncTransforms(); return;
        }
        Assert.Fail("No neutral capture point");
    }
    private static void Dump(Transform player,string label)
    {
        var text=new StringBuilder();
        string Path(Transform t) => t==null?"<none>":t.parent==null?t.name:Path(t.parent)+"/"+t.name;
        foreach(var group in player.GetComponentsInChildren<SortingGroup>(true))
            text.AppendLine($"GROUP {Path(group.transform)} | active={group.isActiveAndEnabled} | layer={group.sortingLayerName}:{SortingLayer.GetLayerValueFromID(group.sortingLayerID)} | order={group.sortingOrder} | root={group.sortAtRoot} | world={group.transform.position} | local={group.transform.localPosition}");
        foreach(var renderer in player.GetComponentsInChildren<Renderer>(true))
        {
            var group=renderer.GetComponentInParent<SortingGroup>();
            text.AppendLine($"RENDER {Path(renderer.transform)} | active={renderer.enabled && renderer.gameObject.activeInHierarchy} | type={renderer.GetType().Name} | layer={renderer.sortingLayerName}:{SortingLayer.GetLayerValueFromID(renderer.sortingLayerID)} | order={renderer.sortingOrder} | group={Path(group!=null?group.transform:null)} | world={renderer.transform.position} | local={renderer.transform.localPosition} | shader={renderer.sharedMaterial?.shader?.name} | queue={renderer.sharedMaterial?.renderQueue}");
        }
        File.WriteAllText(Output+"/"+Phase+"-"+label+".txt",text.ToString());
    }
}
#endif
