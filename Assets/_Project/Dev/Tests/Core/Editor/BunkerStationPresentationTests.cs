#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Subject42.Combat.OrbitalStation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class BunkerStationPresentationTests
{
    private const string Folder = "Assets/_Project/prefabs/UI/Stations/";
    private static T Read<T>(Object target, string name)
    {
        for (var type=target.GetType(); type != null; type=type.BaseType)
        { var field=type.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic); if(field!=null) return (T)field.GetValue(target); }
        throw new MissingFieldException(name);
    }

    [Test]
    public void OptionalRoomFogCoversWholeWallsWithoutOverlapping()
    {
        // Inspect the authored scene without changing any open or unsaved editor scenes.
        var scene = EditorSceneManager.OpenPreviewScene("Assets/_Project/Scenes/MainBuild/MainMenu.unity");
        try
        {
            var rooms = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<BunkerRoomAccess>(true)).ToArray();
            Assert.That(rooms.Length, Is.EqualTo(6));
            var expected = new Dictionary<string, Rect[]>
            {
                ["CharacterSelection"] = new[] { new Rect(-17,4,13,16) },
                ["UpgradeStation"] = new[] { new Rect(-17,-34,34,21) },
                ["AnomalyStation"] = new[] { new Rect(21,-31,26,18) },
                ["Gallery"] = new[] { new Rect(19,-13,29,35) },
                ["Arcade"] = new[] { new Rect(-45,-31,26,18) },
                ["Trial"] = new[] { new Rect(-51,-13,33,18), new Rect(-51,5,33,23) }
            };
            var all = new List<Rect>();
            foreach (var room in rooms)
            {
                var shades = Read<GameObject>(room, "closedFog").GetComponentsInChildren<SpriteRenderer>(true);
                var actual = shades.Select(shade => new Rect((Vector2)shade.bounds.min,(Vector2)shade.bounds.size)).ToArray();
                CollectionAssert.AreEquivalent(expected[room.name], actual, room.name);
                foreach (var shade in shades)
                {
                    Assert.That(shade.color.a, Is.EqualTo(.92f).Within(.0001f));
                    Assert.That(shade.sortingOrder, Is.EqualTo(500));
                    Assert.That(shade.maskInteraction, Is.EqualTo(SpriteMaskInteraction.VisibleOutsideMask));
                }
                var recess = Read<BunkerGateVisual>(room, "gate").GetComponentsInChildren<SpriteRenderer>(true).Single(r => r.name == "Recess");
                var cutout = Read<GameObject>(room, "closedFog").GetComponentsInChildren<SpriteMask>(true).Single();
                Assert.That(cutout.sprite, Is.SameAs(recess.sprite));
                Assert.That(cutout.maskSource, Is.EqualTo(SpriteMask.MaskSource.Sprite));
                Assert.That(Vector3.Distance(cutout.transform.position,recess.transform.position), Is.LessThan(.001f));
                Assert.That(Vector3.Distance(cutout.transform.lossyScale,recess.transform.lossyScale), Is.LessThan(.001f));
                Assert.That(cutout.isCustomRangeActive, Is.True);
                Assert.That(cutout.frontSortingLayerID, Is.EqualTo(SortingLayer.NameToID("Foreground")));
                Assert.That(cutout.backSortingLayerID, Is.EqualTo(SortingLayer.NameToID("Foreground")));
                Assert.That(cutout.frontSortingOrder, Is.EqualTo(501));
                Assert.That(cutout.backSortingOrder, Is.EqualTo(499));
                all.AddRange(actual);
            }
            for (int a = 0; a < all.Count; a++)
                for (int b = a + 1; b < all.Count; b++)
                    Assert.That(all[a].Overlaps(all[b]), Is.False, "Masks must never double-darken shared walls.");
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    [Test]
    public void ModuleCatalogContainsProductionOrbitalArt()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<BunkerSelectionCatalog>(
            "Assets/_Project/Data/SurfaceMap/BunkerSelectionCatalog.asset");
        Assert.That(catalog.modules, Is.Not.Null.And.Not.Empty, "Orbital catalog was not migrated.");
        Assert.That(catalog.modules.Select(m => m.Kind).Distinct().Count(), Is.EqualTo(catalog.modules.Length));
        foreach (var module in catalog.modules)
        {
            Assert.That(module.Icon, Is.Not.Null, module.Kind.ToString());
            Assert.That(module.Icon.rect.width / module.Icon.rect.height, Is.InRange(.65f, 1.5f),
                "Use the round orbital module art, not legacy firearms.");
            var image = new Texture2D(2,2);
            try
            {
                image.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(module.Icon)));
                Assert.That(image.GetPixels32().Count(p => p.a > 0), Is.GreaterThan(100), "Preview must contain rendered weapon art.");
            }
            finally { Object.DestroyImmediate(image); }
        }
    }

    [Test]
    public void ApprovedWindowHasNoUpgradeLamp()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "CharacterSelectionWindow.prefab");
        Assert.That(prefab.GetComponentsInChildren<Transform>(true).Any(t => t.name == "PaintedUpgradeLamp"), Is.False);
        var label = prefab.transform.Find("StationProgressPanel/UpgradeStationButton/Label") as RectTransform;
        Assert.That(label, Is.Not.Null);
        Assert.That(label.anchoredPosition.x, Is.Zero);
    }

    [Test]
    public void SharedStationUsesCalmNeonAndNativeActionStates()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "CharacterSelectionWindow.prefab");
        var root = prefab.GetComponent<Image>();
        Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(root.sprite, out string guid, out long id), Is.True);
        Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"));
        Assert.That(id, Is.EqualTo(1787446774L));
        Assert.That(root.color.grayscale, Is.LessThan(.15f));
        var rim = prefab.transform.Find("PaintedTerminalSurround").GetComponent<Image>();
        Assert.That(rim, Is.Not.Null);
        Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(rim.sprite, out string rimGuid, out long rimId), Is.True);
        Assert.That(rimGuid, Is.EqualTo(guid));
        Assert.That(rimId, Is.EqualTo(5226088587699745793L));
        Assert.That(rim.raycastTarget, Is.False);
        Assert.That(prefab.transform.Find("StationProgressPanel").GetComponent<Image>().enabled, Is.False,
            "The stretch-to-parent progress image would cover the station content.");
        var actions = prefab.GetComponentsInChildren<PixelMenuButton>(true);
        Assert.That(actions.Length, Is.EqualTo(5));
        foreach (var action in actions)
        {
            Assert.That(action.transition, Is.EqualTo(Selectable.Transition.ColorTint));
            Assert.That(action.colors.highlightedColor.grayscale, Is.GreaterThan(action.colors.normalColor.grayscale + .3f));
            Assert.That(action.colors.disabledColor.grayscale, Is.LessThan(action.colors.normalColor.grayscale));
        }
    }

    [UnityTest]
    public IEnumerator AllStationsReuseApprovedWindow()
    {
        SetResolution();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        BunkerSelectionWindow common = null;
        int station = 0;
        Directory.CreateDirectory(BunkerStationPresentationAuthoring.Output);
        foreach (Action open in new Action[] { panels.OpenCharacterSelection, panels.OpenWeaponSelection,
                     panels.OpenUpgrade, panels.OpenAnomalyStabilizers })
        {
            open();
            yield return null;
            var window = Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w => w.IsOpen);
            if (common == null) common = window;
            Assert.That(window, Is.SameAs(common), "All station frames must have one owner.");
            Assert.That(window.GetComponentsInChildren<BunkerSelectionCardView>().Length, Is.GreaterThan(0));
            foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                LocalizationService.Instance.SetLanguage(language);
                yield return null;
                Canvas.ForceUpdateCanvases();
                foreach (var label in window.GetComponentsInChildren<TMP_Text>())
                {
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextOverflowing, Is.False, label.name + ": " + label.text);
                }
                yield return null;
                yield return null;
                File.WriteAllLines(BunkerStationPresentationAuthoring.Output + "/" + station + "-cards.txt",
                    window.GetComponentsInChildren<BunkerSelectionCardView>().Select(c =>
                    { var image=Read<Image>(c,"icon"); return c.EntryId+" sprite="+image.sprite+" enabled="+image.enabled+
                        " active="+image.gameObject.activeInHierarchy+" cull="+image.canvasRenderer.cull+" tint="+image.color+
                        " rect="+image.rectTransform.rect+" scale="+image.rectTransform.lossyScale; }));
                string path = BunkerStationPresentationAuthoring.Output + "/" + station + "-" + language + ".png";
                if (File.Exists(path)) File.Delete(path);
                ScreenCapture.CaptureScreenshot(path);
                yield return CoreTestSupport.Await(() => File.Exists(path));
            }
            if (station == 0)
            {
                var close = window.GetComponentsInChildren<PixelMenuButton>().Single(b => b.name == "BackButton");
                EventSystem.current.SetSelectedGameObject(null);
                var pointer = new PointerEventData(EventSystem.current);
                ExecuteEvents.Execute(close.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                yield return new WaitForSecondsRealtime(.18f);
                var normal = close.targetGraphic.canvasRenderer.GetColor();
                ExecuteEvents.Execute(close.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                yield return new WaitForSecondsRealtime(.18f);
                Assert.That(close.targetGraphic.canvasRenderer.GetColor().grayscale, Is.GreaterThan(normal.grayscale + .3f));
                string path = BunkerStationPresentationAuthoring.Output + "/0-hover-neon.png";
                if (File.Exists(path)) File.Delete(path);
                ScreenCapture.CaptureScreenshot(path);
                yield return CoreTestSupport.Await(() => File.Exists(path));
                ExecuteEvents.Execute(close.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                yield return new WaitForSecondsRealtime(.18f);
                Assert.That(close.targetGraphic.canvasRenderer.GetColor().grayscale,
                    Is.EqualTo(normal.grayscale).Within(.05f));
            }

            if (station == 2)
            {
                var grid = window.GetComponentInChildren<PermanentGridBunkerPanel>();
                Assert.That(grid, Is.Not.Null);
                var buy = Read<Button>(grid, "purchase");
                Assert.That(buy, Is.TypeOf<PixelMenuButton>());
                Assert.That(buy.interactable, Is.False);
                CurrencyManager.Instance.AddGold(100);
                int before = CurrencyManager.Instance.TotalGold;
                var cell = grid.GetComponentsInChildren<Button>().Single(b => b.name == "GridCell_2_0");
                cell.onClick.Invoke();
                yield return null;
                Assert.That(buy.interactable, Is.True);
                buy.onClick.Invoke();
                Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(before - 50));
                Assert.That(Subject42.Combat.Telekinetic.PermanentGridProgression.UnlockedCount(
                    Subject42.Combat.Telekinetic.PermanentGridProgression.ReadMask()), Is.EqualTo(9));
            }

            panels.CloseAll(false);
            Assert.That(window.IsOpen, Is.False);
            station++;
        }
    }

    [UnityTest]
    public IEnumerator PurchasesLocksAndReopeningDoNotLeakState()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExercisePurchases();
    }

    // Allocate captured locals after EnterPlayMode's domain reload.
    private static IEnumerator ExercisePurchases()
    {
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        CurrencyManager.Instance.AddGold(2000);
        panels.OpenWeaponSelection(); yield return null;
        var window = Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w => w.IsOpen);
        var displayed = Read<BunkerSelectionWindowModel>(window,"model");
        Assert.That(displayed, Is.Not.Null);
        CollectionAssert.AreEqual(new[] { "Pistol", "Shotgun", "Sniper" }, displayed.Entries.Select(e => e.Id));
        Assert.That(displayed.Entries.Single(e => e.Id == "Shotgun").Locked, Is.False);
        Assert.That(displayed.Entries.Single(e => e.Id == "Sniper").Locked, Is.True);
        Assert.That(displayed.Entries.First().Progression.CompactDisplay, Is.True);
        Assert.That(displayed.Entries.First().Progression.BonusText, Is.Null.Or.Empty);
        var itemDetail = window.GetComponentInChildren<BunkerStationItemDetail>();
        Assert.That(itemDetail.transform.Find("ItemInformationFrame").GetComponent<Image>().raycastTarget, Is.False);
        Assert.That(Read<Image>(itemDetail,"accent").gameObject.activeSelf, Is.False);
        File.WriteAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "model entries="+displayed.Entries.Count+"\n");
        var locked = displayed.Entries.First(e => e != null && e.Locked);
        File.AppendAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "locked="+locked.Id+"\n");
        var card = window.GetComponentsInChildren<BunkerSelectionCardView>().First(c => c.EntryId == locked.Id);
        File.AppendAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "card="+card.name+" button="+card.GetComponent<Button>()+"\n");
        card.GetComponent<Button>().onClick.Invoke();
        File.AppendAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "card clicked\n");
        Assert.That(Read<BunkerSelectionEntryModel>(window,"selected").Id, Is.EqualTo(locked.Id));
        var item = Read<BunkerProgressionView>(window,"itemProgression");
        File.AppendAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "item="+item+"\n");
        Assert.That(item.gameObject.activeInHierarchy, Is.False, "Locked content exposes its unlock condition, not item upgrades.");
        panels.OpenUpgrade(); yield return null;
        File.AppendAllText(BunkerStationPresentationAuthoring.Output+"/interaction-trace.txt", "upgrade opened\n");
        Assert.That(Read<BunkerSelectionEntryModel>(window,"selected").IsPermanentGrid, Is.True,
            "The permanent constructor grid must stay first in the upgrades station.");
        window.GetComponentsInChildren<BunkerSelectionCardView>().Single(c => c.EntryId == MetaUpgradeType.Hp.ToString()).GetComponent<Button>().onClick.Invoke();
        yield return null;
        var target = Read<BunkerSelectionEntryModel>(window,"selected");
        Assert.That(target.Id, Is.EqualTo(MetaUpgradeType.Hp.ToString()));
        var hold = Read<Button>(item,"upgradeButton").GetComponent<HoldInvestmentInput>();
        int before = CurrencyManager.Instance.TotalGold;
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(hold.gameObject, pointer, ExecuteEvents.pointerDownHandler);
        yield return new WaitForSeconds(.25f);
        ExecuteEvents.Execute(hold.gameObject, pointer, ExecuteEvents.pointerUpHandler);
        int spent = before - CurrencyManager.Instance.TotalGold;
        Assert.That(spent, Is.GreaterThan(0));
        Assert.That(MetaProgressionManager.Instance.GetInvestedGold(MetaUpgradeType.Hp), Is.EqualTo(spent));
        // An open-source change must cancel held investment, with no later debit.
        ExecuteEvents.Execute(hold.gameObject, pointer, ExecuteEvents.pointerDownHandler);
        panels.OpenAnomalyStabilizers();
        int afterClose = CurrencyManager.Instance.TotalGold;
        yield return new WaitForSeconds(.25f);
        Assert.That(CurrencyManager.Instance.TotalGold, Is.EqualTo(afterClose));
        panels.OpenCharacterSelection(); yield return null;
        Assert.That(Read<BunkerSelectionEntryModel>(window,"selected").IsCharacter, Is.True);
        Assert.That(item.gameObject.activeSelf, Is.False);
        // All authored future subjects remain anonymous in both cards and details.
        foreach (var entry in Read<BunkerSelectionWindowModel>(window,"model").Entries.Where(e => e.Locked))
        {
            Assert.That(entry.CharacterVisual, Is.Null); Assert.That(entry.Icon, Is.Null);
            Assert.That(entry.Feature, Is.Null.Or.Empty); Assert.That(entry.Stats, Is.Empty);
        }
        var stationProgress = Read<BunkerProgressionView>(window,"stationProgress");
        var stationInput = Read<Button>(stationProgress,"upgradeButton").GetComponent<HoldInvestmentInput>();
        int stationGold = CurrencyManager.Instance.TotalGold;
        int stationCost = BunkerStationProgressionService.Instance.GetUpgradeCost(BunkerStationId.Character);
        ExecuteEvents.Execute(stationInput.gameObject,pointer,ExecuteEvents.pointerDownHandler);
        yield return CoreTestSupport.Await(() => BunkerStationProgressionService.Instance.GetLevel(BunkerStationId.Character)==2);
        ExecuteEvents.Execute(stationInput.gameObject,pointer,ExecuteEvents.pointerUpHandler);
        Assert.That(stationGold-CurrencyManager.Instance.TotalGold,Is.EqualTo(stationCost+
            BunkerStationProgressionService.Instance.GetInvestedGold(BunkerStationId.Character)),"Exactly one station investment owner.");
        Assert.That(Read<BunkerSelectionWindowModel>(window,"model").Entries.Count(e=>!e.Locked),Is.GreaterThan(1));
        var subject=Read<BunkerSelectionWindowModel>(window,"model").Entries.First(e=>!e.Locked && e.Id!=RunSelectionManager.Instance.SelectedCharacter.Id.ToString());
        window.GetComponentsInChildren<BunkerSelectionCardView>().First(c=>c.EntryId==subject.Id).GetComponent<Button>().onClick.Invoke();
        Read<Button>(window,"confirmButton").onClick.Invoke();
        Assert.That(RunSelectionManager.Instance.SelectedCharacter.Id.ToString(),Is.EqualTo(subject.Id));
        Assert.That(window.IsOpen,Is.False);
        panels.OpenAnomalyStabilizers();
        var chosenAnomaly=Read<BunkerSelectionEntryModel>(window,"selected");
        Read<Button>(window,"confirmButton").onClick.Invoke();
        Assert.That(RunSelectionManager.Instance.SelectedAnomalyStabilizer.Id,Is.EqualTo(chosenAnomaly.Id));
        CurrencyManager.Instance.AddGold(-CurrencyManager.Instance.TotalGold);
        foreach (Action open in new Action[] { panels.OpenCharacterSelection, panels.OpenWeaponSelection,
                     panels.OpenUpgrade, panels.OpenAnomalyStabilizers })
        {
            open(); yield return null;
            foreach (var progression in window.GetComponentsInChildren<BunkerProgressionView>())
                Assert.That(Read<Button>(progression,"upgradeButton").interactable, Is.False);
        }
        panels.CloseAll(false);
        Assert.That(Read<IBunkerSelectionSource>(window,"source"), Is.Null, "Closed windows must release their source subscriptions.");
        // The real progression services re-read these stored values when sources prepare.
        foreach (var id in new[] {BunkerStationId.Character,BunkerStationId.Weapon,BunkerStationId.Upgrades,BunkerStationId.Anomaly})
            PlayerPrefs.SetInt("BunkerStationLevel_"+id,3);
        PlayerPrefs.SetInt("META_HP_LEVEL",MetaProgressionManager.Instance.MaxLevel);
        PlayerPrefs.SetInt("META_ORBITAL_MODULE_LEVEL_Pistol",MetaProgressionManager.Instance.MaxLevel);
        foreach (var anomaly in AssetDatabase.LoadAssetAtPath<BunkerSelectionCatalog>("Assets/_Project/Data/SurfaceMap/BunkerSelectionCatalog.asset").anomalies)
            PlayerPrefs.SetInt("META_ANOMALY_LEVEL_"+anomaly.Id,anomaly.MaxMetaLevel);
        foreach (Action open in new Action[] { panels.OpenCharacterSelection, panels.OpenWeaponSelection,panels.OpenUpgrade,panels.OpenAnomalyStabilizers })
        {
            open(); yield return null;
            var frame=window.transform.Find("PaintedTerminalSurround");
            Assert.That(frame, Is.Not.Null);
            foreach (var progression in window.GetComponentsInChildren<BunkerProgressionView>())
                Assert.That(Read<Button>(progression,"upgradeButton").gameObject.activeSelf, Is.False,"Maxed upgrades must hide purchase.");
            panels.CloseAll(false);
        }
    }

    [UnityTest]
    public IEnumerator CommonFrameChangesAndItemContentStayIndependent()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseArchitecture();
    }

    private static IEnumerator ExerciseArchitecture()
    {
        var panels=Object.FindFirstObjectByType<BunkerPanelManager>();
        panels.OpenCharacterSelection();
        var window=Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w=>w.IsOpen);
        var frame=window.GetComponent<Image>();
        var characterPortrait=Read<Image>(Read<BunkerSelectionDetailView>(window,"detailView"),"portrait");
        var characterSprite=characterPortrait.sprite;
        Color original=frame.color;
        Color marker=new Color(.4f,.7f,.6f);
        try
        {
            frame.color=marker;
            foreach(Action open in new Action[]{panels.OpenWeaponSelection,panels.OpenUpgrade,panels.OpenAnomalyStabilizers,panels.OpenCharacterSelection})
            {
                open(); yield return null;
                var active=Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w=>w.IsOpen);
                Assert.That(active,Is.SameAs(window));
                Assert.That(frame.color,Is.EqualTo(marker),"One frame change must reach every station.");
                Assert.That(characterPortrait.sprite,Is.SameAs(characterSprite),"Specialized item binding must not change character art.");
            }
        }
        finally { frame.color=original; panels.CloseAll(false); }
    }

    [Serializable] private sealed class Pref { public string key; public bool exists; public int value; }
    [Serializable] private sealed class Prefs { public List<Pref> values = new(); }
    private const string Backup = "BunkerStations.PreferenceBackup";
    [SetUp] public void Preserve()
    {
        Directory.CreateDirectory(BunkerStationPresentationAuthoring.Output);
        if (string.IsNullOrEmpty(SessionState.GetString(Backup,"")))
        {
            var keys = new List<string>();
            foreach (var id in Enum.GetValues(typeof(BunkerStationId)))
            { keys.Add("BunkerStationLevel_"+id); keys.Add("BunkerStationInvested_"+id); }
            foreach (var kind in Enum.GetValues(typeof(OrbitalModuleKind)))
            { keys.Add("META_ORBITAL_MODULE_LEVEL_"+kind); keys.Add("META_ORBITAL_MODULE_INVESTED_"+kind); }
            foreach (var type in Enum.GetValues(typeof(MetaUpgradeType))) keys.Add("META_UPGRADE_INVESTED_"+type);
            keys.AddRange(new[] { "META_HP_LEVEL", "META_DAMAGE_LEVEL", "META_MOVE_SPEED_LEVEL", "META_XP_GAIN_LEVEL", "META_GOLD_GAIN_LEVEL", "META_PICKUP_RADIUS_LEVEL" });
            var catalog = AssetDatabase.LoadAssetAtPath<BunkerSelectionCatalog>("Assets/_Project/Data/SurfaceMap/BunkerSelectionCatalog.asset");
            foreach (var anomaly in catalog.anomalies)
            { keys.Add("META_ANOMALY_LEVEL_"+anomaly.Id); keys.Add("META_ANOMALY_INVESTED_"+anomaly.Id); }
            var saved = new Prefs();
            foreach (string key in keys) saved.values.Add(new Pref {key=key,exists=PlayerPrefs.HasKey(key),value=PlayerPrefs.GetInt(key)});
            SessionState.SetString(Backup,JsonUtility.ToJson(saved));
        }
        CoreTestSupport.PreservePreferences();
        PlayerPrefs.SetInt("TOTAL_GOLD",0);
        foreach (var pref in JsonUtility.FromJson<Prefs>(SessionState.GetString(Backup, "")).values)
            PlayerPrefs.DeleteKey(pref.key);
    }
    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
        string json=SessionState.GetString(Backup,"");
        if (!string.IsNullOrEmpty(json))
        {
            var values=JsonUtility.FromJson<Prefs>(json).values;
            foreach (var pref in values)
                if (pref.exists) PlayerPrefs.SetInt(pref.key,pref.value); else PlayerPrefs.DeleteKey(pref.key);
            foreach (var pref in values)
            {
                Assert.That(PlayerPrefs.HasKey(pref.key),Is.EqualTo(pref.exists),pref.key);
                if(pref.exists) Assert.That(PlayerPrefs.GetInt(pref.key),Is.EqualTo(pref.value),pref.key);
            }
            File.WriteAllText(BunkerStationPresentationAuthoring.Output+"/preferences-restored.txt","PASS: all "+values.Count+" station/item keys restored; common gold/language/unlocks restored by CoreTestSupport.");
        }
        PlayerPrefs.Save(); SessionState.EraseString(Backup);
    }
    private static void SetResolution()
    {
        BunkerDebugTools.SetGameView1600();
    }
}
#endif
