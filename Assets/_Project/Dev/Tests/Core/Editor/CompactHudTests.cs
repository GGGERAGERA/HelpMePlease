#if UNITY_EDITOR
using System.IO;
using System.Collections;
using System.Linq;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TMPro;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public sealed class CompactHudTests
{
    [Test]
    public void CombatVitalsAreAuthoredAndVisibleInEditMode()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CompactHudTestData.Folder + "GameplayHUD.prefab");
        var hud = prefab.GetComponentInChildren<HUDManager>(true);
        var data = new SerializedObject(hud);
        var vitals = (Component)data.FindProperty("combatVitals").objectReferenceValue;
        Assert.That(vitals, Is.Not.Null);
        Assert.That(vitals.gameObject.activeSelf, Is.True);
        Assert.That(vitals.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
        Assert.That(((RectTransform)vitals.transform).sizeDelta, Is.EqualTo(new Vector2(310f, 74f)));
        foreach (string field in new[] { "healthText", "currencyText" })
        {
            var text = (TMP_Text)data.FindProperty(field).objectReferenceValue;
            Assert.That(text.transform.IsChildOf(vitals.transform), Is.True, field);
        }
        var timer = (TMP_Text)data.FindProperty("timerText").objectReferenceValue;
        var objective = (Component)data.FindProperty("routeProgressView").objectReferenceValue;
        Assert.That(timer.transform.IsChildOf(objective.transform), Is.True, "Countdown follows the sector objective");
        var portrait = (Image)new SerializedObject(vitals).FindProperty("portrait").objectReferenceValue;
        Assert.That(portrait.transform.IsChildOf(vitals.transform), Is.True);
        Assert.That(portrait.raycastTarget, Is.False);
        Assert.That(vitals.transform.Find("Relay stabilization").gameObject.activeSelf, Is.False);
        Assert.That(((GameObject)data.FindProperty("bossHpPanel").objectReferenceValue).activeSelf, Is.False);
    }

    [TestCase(NoDamageChallengeState.Completed)]
    [TestCase(NoDamageChallengeState.Failed)]
    public void MechanicNoticeHidesEntirePanelAfterTimeoutAndCanShowAgain(NoDamageChallengeState state)
    {
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic;
        var instanceField = typeof(LocalizationService).GetField("<Instance>k__BackingField",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var previousService = LocalizationService.Instance;
        var services = new GameObject("Mechanic notice test services");
        services.SetActive(false);
        var service = services.AddComponent<LocalizationService>();
        var serviceData = new SerializedObject(service);
        serviceData.FindProperty("table").objectReferenceValue = AssetDatabase.LoadAssetAtPath<LocalizationTable>(
            "Assets/_Project/Data/Localization/LocalizationTable.asset");
        serviceData.ApplyModifiedPropertiesWithoutUndo();
        instanceField.SetValue(null, service);
        var root = PrefabUtility.LoadPrefabContents(CompactHudTestData.Folder + "GameplayHUD.prefab");
        var view = root.GetComponent<LevelMechanicsPanel>();
        void Invoke(string name) => typeof(LevelMechanicsPanel).GetMethod(name, fields).Invoke(view, null);
        try
        {
            var challenge = services.AddComponent<NoDamageChallenge>();
            typeof(NoDamageChallenge).GetField("<State>k__BackingField", fields).SetValue(challenge, state);
            var data = new SerializedObject(view);
            data.FindProperty("noDamageChallenge").objectReferenceValue = challenge;
            data.ApplyModifiedPropertiesWithoutUndo();
            var panel = (GameObject)data.FindProperty("panelRoot").objectReferenceValue;
            Invoke("OnEnable");
            Invoke("Update");
            Assert.That(panel.activeSelf, Is.True, "A new result should show its explanation.");
            typeof(LevelMechanicsPanel).GetField("noticeUntil", fields).SetValue(view, Time.unscaledTime - 1f);
            Invoke("Update");
            Assert.That(panel.activeSelf, Is.False, "The background must disappear with the explanation.");
            Invoke("Update");
            Assert.That(panel.activeSelf, Is.False, "An unchanged result must not reopen the panel.");
            Invoke("OnDisable");
            Invoke("OnEnable");
            Invoke("Update");
            Assert.That(panel.activeSelf, Is.True, "Re-entering the HUD should show current context again.");
        }
        finally
        {
            Invoke("OnDisable");
            PrefabUtility.UnloadPrefabContents(root);
            Object.DestroyImmediate(services);
            instanceField.SetValue(null, previousService);
        }
    }

    [Test]
    public void MapExitUsesTheSameDoorwayAsTheSectorExit()
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(CompactHudTestData.Folder + "GameplayHUD.prefab");
        var map = root.GetComponentInChildren<TacticalMapHUD>(true);
        var data = new SerializedObject(map);
        var marker = (TacticalMapMarker)data.FindProperty("exitMarker").objectReferenceValue;
        var lines = data.FindProperty("exitDoorway");
        var strokes = ((Vector2 From, Vector2 To)[])typeof(ProductionSectorExit).GetField(
            "DoorwayStrokes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);

        Assert.That(lines.arraySize, Is.EqualTo(strokes.Length));
        for (int i = 0; i < strokes.Length; i++)
        {
            var line = (Image)lines.GetArrayElementAtIndex(i).objectReferenceValue;
            Assert.That(line, Is.Not.Null, $"Exit stroke {i}");
            Assert.That(line.raycastTarget, Is.False);
            var rect = line.rectTransform;
            Assert.That(rect.parent, Is.SameAs(marker.Rect));
            Assert.That(rect.sizeDelta.y, Is.EqualTo(2f));
            var extent = (Vector2)(rect.localRotation * Vector3.right) * ((rect.sizeDelta.x - 2f) / 2f);
            Assert.That(Vector2.Distance(rect.anchoredPosition - extent, strokes[i].From * 16f),
                Is.LessThan(.001f), $"Start of stroke {i}");
            Assert.That(Vector2.Distance(rect.anchoredPosition + extent, strokes[i].To * 16f),
                Is.LessThan(.001f), $"End of stroke {i}");
        }
    }

    [Test]
    public void ExistingButtonsRemainClickable()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(CompactHudTestData.Folder+"GameplayHUD.prefab");
        foreach(var button in prefab.GetComponentsInChildren<Button>(true))
            Assert.That(button.targetGraphic!=null && button.targetGraphic.raycastTarget, Is.True, button.name);
    }

}
public sealed class CompactHudPlayTests
{
    [SetUp] public void Preserve() => CoreTestSupport.PreservePreferences();
    [UnitySetUp] public IEnumerator Begin() { Set1080p(); return CoreTestSupport.BeginRun(); }
    static void Set1080p()
    {
        var assembly=typeof(Editor).Assembly;
        var sizesType=assembly.GetType("UnityEditor.GameViewSizes");
        var singleton=typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
        var sizes=singleton.GetProperty("instance").GetValue(null);
        var group=sizesType.GetMethod("GetGroup").Invoke(sizes,new object[]{0});
        var groupType=group.GetType();
        var count=(int)groupType.GetMethod("GetTotalCount").Invoke(group,null);
        int index=-1;
        for(int i=0;i<count;i++)
        {
            var size=groupType.GetMethod("GetGameViewSize").Invoke(group,new object[]{i});
            var type=size.GetType();
            if((int)type.GetProperty("width").GetValue(size)==1920 && (int)type.GetProperty("height").GetValue(size)==1080)
            { index=i; break; }
        }
        if(index<0)
        {
            var sizeType=assembly.GetType("UnityEditor.GameViewSize");
            var mode=System.Enum.ToObject(assembly.GetType("UnityEditor.GameViewSizeType"),1);
            var size=System.Activator.CreateInstance(sizeType,new object[]{mode,1920,1080,"HUD QA 1080p"});
            groupType.GetMethod("AddCustomSize").Invoke(group,new[]{size}); index=count;
        }
        var view=EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
        view.GetType().GetProperty("selectedSizeIndex").SetValue(view,index);
        view.Show();
    }
    [UnityTearDown] public IEnumerator Cleanup() => CoreTestSupport.CleanupPlayMode();
    [UnityTest]
    public IEnumerator CombatHudAt1080p()
    {
        Application.runInBackground = true;

        Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(new Vector2Int(1920,1080)));
        var hud = Object.FindFirstObjectByType<HUDManager>();
        yield return CoreTestSupport.Await(() => hud.IsInformationVisible);
        yield return new WaitForSecondsRealtime(7);
        Assert.That(Object.FindFirstObjectByType<BulletTimeHudView>(), Is.Not.Null);
        hud.SetThreat(78, ThreatTier.Tier4);
        var meter = CompactHudTestData.Get<RunPressureMeter>(hud, "pressureMeter");
        var fill = CompactHudTestData.Get<Image>(meter, "fillImage");
        Assert.That(fill.rectTransform.anchorMax.x, Is.EqualTo(.78f).Within(.0001f));
        Assert.That(fill.color, Is.EqualTo(RunPressureMeter.StageColor(ThreatTier.Tier4)));
        hud.SetThreat(0, ThreatTier.Tier1);
        Assert.That(fill.rectTransform.anchorMax.x, Is.Zero);
        Assert.That(fill.color, Is.EqualTo(RunPressureMeter.StageColor(ThreatTier.Tier1)));
        var map = CompactHudTestData.Get<TacticalMapHUD>(hud,"tacticalMap");
        Assert.That(map.LayoutRoot.GetComponentsInChildren<TMP_Text>(true), Is.Empty);
        Directory.CreateDirectory("Artifacts/GeneratedQA/CompactHud");
        var player=Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
        var health=player.GetComponent<PlayerHealth>();
        var healthBar=CompactHudTestData.Get<HudBar>(hud,"healthBar");
        var healthSlider=CompactHudTestData.Get<Slider>(healthBar,"slider");
        health.SetRuntimeHealth(100,78);
        Assert.That(healthSlider.value,Is.EqualTo(78));
        hud.BindPlayer(null); health.SetCurrentHealth(65);
        Assert.That(healthSlider.value,Is.EqualTo(78),"Released player must not write HUD.");
        hud.BindPlayer(player); Assert.That(healthSlider.value,Is.EqualTo(65),"Rebind snapshots current health.");
        health.Heal(13); Assert.That(healthSlider.value,Is.EqualTo(78));
        var bossObject=new GameObject("HUD boss probe"); bossObject.SetActive(false);
        var boss=bossObject.AddComponent<EnemyHealth>();
        var bossData=new SerializedObject(boss);bossData.FindProperty("isBoss").boolValue=true;bossData.ApplyModifiedPropertiesWithoutUndo();
        bossObject.SetActive(true);boss.SetRuntimeMaxHealth(100);
        var bossPanel=CompactHudTestData.Get<GameObject>(hud,"bossHpPanel");var bossSlider=CompactHudTestData.Get<Slider>(hud,"bossHpSlider");
        Assert.That(bossPanel.activeSelf,Is.True);boss.TakeDamage(10,Vector2.zero);Assert.That(bossSlider.value,Is.EqualTo(90));
        bossObject.SetActive(false);Assert.That(bossPanel.activeSelf,Is.False);
        bossObject.SetActive(true);Assert.That(bossPanel.activeSelf,Is.True);Object.Destroy(bossObject);
        yield return null;Assert.That(bossPanel.activeSelf,Is.False);
        var abilityView=Object.FindFirstObjectByType<BulletTimeHudView>();
        Assert.That(abilityView.GetComponentsInChildren<Slider>(true), Is.Empty,
            "Pointer control is a hint, not a legacy energy meter.");
        Assert.That(abilityView.GetComponentsInChildren<TMP_Text>(true), Is.Empty);
        Assert.That(abilityView.raycastTarget, Is.False);
        var spaceKey = hud.GetComponentInChildren<PixelKeyHintGraphic>();
        Assert.That(spaceKey, Is.Not.Null);
        Assert.That(spaceKey.raycastTarget, Is.False);
        Assert.That(((RectTransform)abilityView.transform).anchoredPosition.x, Is.GreaterThan(230f));
        Canvas.ForceUpdateCanvases();
        Assert.That(abilityView.canvasRenderer.GetMesh().vertexCount, Is.GreaterThan(0));
        var shift = player.GetComponentInChildren<Subject42.Combat.OrbitalStation.OrbitalCenterShift>();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var lateUpdate = typeof(BulletTimeHudView).GetMethod("LateUpdate", flags);
        var held = typeof(BulletTimeHudView).GetField("pointerHeld", flags);
        var slowActive = typeof(BulletTimeHudView).GetField("slowTimeActive", flags);
        var advance = shift.GetType().GetMethod("AdvancePointer", flags);
        if (Application.isFocused)
        {
            advance.Invoke(shift, new object[] { true, true, false, (Vector2)player.transform.position + Vector2.right, .016f });
            lateUpdate.Invoke(abilityView, null);
            Assert.That((bool)held.GetValue(abilityView), Is.True);
            advance.Invoke(shift, new object[] { false, false, false, (Vector2)player.transform.position, .016f });
            lateUpdate.Invoke(abilityView, null);
            Assert.That((bool)held.GetValue(abilityView), Is.False);
        }
        var station = player.GetComponentInChildren<Subject42.Combat.OrbitalStation.OrbitalStationRuntime>();
        station.BulletTime.Tick(true, .016f);
        lateUpdate.Invoke(abilityView, null);
        Assert.That((bool)slowActive.GetValue(abilityView), Is.True);
        station.BulletTime.Release();
        lateUpdate.Invoke(abilityView, null);
        Assert.That((bool)slowActive.GetValue(abilityView), Is.False);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/CompactHud/orbit-control-hint.png");
        yield return new WaitForSecondsRealtime(.5f);
        // Compare charge with the same inactive tint, using the real production HUD.
        station.enabled = false;
        health.DebugInvulnerable = true;
        yield return new WaitForSecondsRealtime(.5f);
        try
        {
            station.BulletTime.Reset();
            yield return CaptureCharge("full");
            var fullCharge = abilityView.canvasRenderer.GetMesh();
            var fullVertices = fullCharge.vertices;
            var fullColors = fullCharge.colors32;
            station.BulletTime.Tick(true, 1.5f);
            station.BulletTime.Release();
            yield return CaptureCharge("half");
            var partialCharge = abilityView.canvasRenderer.GetMesh();
            var partialVertices = partialCharge.vertices;
            Assert.That(partialVertices.SequenceEqual(fullVertices) &&
                partialCharge.colors32.SequenceEqual(fullColors), Is.False,
                "Remaining Bullet Time charge must be visible even when Shift is released.");
            station.BulletTime.Tick(true, 1f);
            yield return CaptureCharge("low-active");
            station.BulletTime.Tick(true, 2f);
            yield return CaptureCharge("empty");
            Assert.That(abilityView.canvasRenderer.GetMesh().vertices.SequenceEqual(partialVertices), Is.False,
                "Exhausted charge must look different from partial charge.");
            station.BulletTime.Tick(false, 3f);
            yield return CaptureCharge("recharging");
            Assert.That(abilityView.canvasRenderer.GetMesh().vertices.SequenceEqual(partialVertices), Is.True,
                "Recharging to the same energy must restore the same fill.");
            float pausedEnergy = station.BulletTime.Energy;
            var pause = Object.FindFirstObjectByType<PauseMenuUI>();
            station.enabled = true;
            pause.Pause();
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(station.BulletTime.Energy, Is.EqualTo(pausedEnergy));
            pause.Resume();
            station.enabled = false;
            station.BulletTime.Tick(false, 3f);
            hud.BindPlayer(null);
            yield return null;
            hud.BindPlayer(player);
            yield return CaptureCharge("ready-after-rebind");
            Assert.That(abilityView.canvasRenderer.GetMesh().vertices.SequenceEqual(fullVertices), Is.True,
                "A re-bound HUD must snapshot the current full charge.");
        }
        finally
        {
            station.enabled = true;
        }

        IEnumerator CaptureCharge(string state)
        {
            lateUpdate.Invoke(abilityView, null);
            Canvas.ForceUpdateCanvases();
            ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/CompactHud/bullet-time-" + state + ".png");
            yield return new WaitForSecondsRealtime(.15f);
        }
    }

}
static class CompactHudTestData
{
    public const string Folder="Assets/_Project/prefabs/UI/HUD/";
    public static T Get<T>(Object target,string field) where T:Object =>
        new SerializedObject(target).FindProperty(field).objectReferenceValue as T;
}
#endif
