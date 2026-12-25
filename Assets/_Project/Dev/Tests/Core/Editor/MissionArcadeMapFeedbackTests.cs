#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public sealed class MissionArcadeMapFeedbackTests
{
    [SetUp] public void Preserve() => CoreTestSupport.PreservePreferences();
    [UnityTearDown] public IEnumerator Cleanup() => CoreTestSupport.CleanupPlayMode();
    const string Prefabs="Assets/_Project/prefabs/";
    const string AtlasGuid="3913b1f1fea8fa14db133feab25f3250";
    static GameObject Load(string path)=>AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs+path);
    static Transform Child(GameObject root,string name)=>root.GetComponentsInChildren<Transform>(true).Single(x=>x.name==name);
    static void CheckAtlas(Image image,bool fill)
    {
        Assert.That(image,Is.Not.Null);
        Assert.That(image.sprite,Is.Not.Null);
        Assert.That(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(image.sprite)),Is.EqualTo(AtlasGuid));
        Assert.That(image.type,Is.EqualTo(Image.Type.Sliced));
        Assert.That(image.fillCenter,Is.EqualTo(fill));
    }
    static void CheckButton(GameObject root,string name)
    {
        var b=Child(root,name).GetComponent<Button>();
        Assert.That(b,Is.TypeOf<PixelMenuButton>());
        Assert.That(b.transition,Is.EqualTo(Selectable.Transition.ColorTint));
        Assert.That(b.colors.highlightedColor.grayscale,Is.GreaterThan(b.colors.normalColor.grayscale+.3f));
        CheckAtlas(b.targetGraphic as Image,true);
    }
    [Test]
    public void MissionOperatorUsesCleanOriginalFrameAndVisibleActions()
    {
        var root=Load("Bunker/Missions/PF_MissionPanel.prefab");
        CheckAtlas(Child(root,"Rim").GetComponent<Image>(),false);
        CheckAtlas(Child(root,"Fill").GetComponent<Image>(),true);
        Assert.That(Child(root,"Radio").gameObject.activeSelf,Is.False);
        Assert.That(Child(root,"Comms").gameObject.activeSelf,Is.False);
        CheckButton(root,"Action"); CheckButton(root,"Leave");
    }
    [Test]
    public void OrbitalMachineRetainsThreeFramedReelsAndFunctionalControls()
    {
        var root=Load("UI/Stations/OrbitalSlotPanel.prefab");
        CheckAtlas(Child(root,"Panel Border").GetComponent<Image>(),false);
        CheckAtlas(Child(root,"Readout Border").GetComponent<Image>(),false);
        CheckAtlas(Child(root,"Panel").GetComponent<Image>(),true);
        var serialized=new SerializedObject(root.GetComponent<BunkerOrbitalSlotPanel>());
        var borders=serialized.FindProperty("reelBorders");
        Assert.That(borders.arraySize,Is.EqualTo(3));
        for(int i=0;i<3;i++) CheckAtlas((Image)borders.GetArrayElementAtIndex(i).objectReferenceValue,false);
        foreach(var prop in new[]{"walletText","rewardText","statusText","pendingText","hintText"})
            Assert.That(serialized.FindProperty(prop).objectReferenceValue,Is.Not.Null,prop);
        CheckButton(root,"Close"); CheckButton(root,"Spin");
    }
    [UnityTest]
    public IEnumerator OrbitalMachineLiveSpinKeepsOutcomeAndCloses()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return ExerciseOrbitalMachine();
    }

    private static IEnumerator ExerciseOrbitalMachine()
    {
        yield return CoreTestSupport.LoadBunker();
        LocalizationService.EnsureExists().SetLanguage(GameLanguage.Russian);
        OrbitalSlotMachine.ClearPending();
        var currency = CurrencyManager.Instance;
        currency.AddGoldExact(OrbitalSlotMachine.Stake);
        var manager = Object.FindFirstObjectByType<BunkerPanelManager>();
        manager.OpenOrbitalSlot();
        yield return null;
        var panel = Object.FindFirstObjectByType<BunkerOrbitalSlotPanel>();
        Assert.That(panel, Is.Not.Null);
        T Read<T>(string field) => (T)typeof(BunkerOrbitalSlotPanel).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(panel);
        var spin = Read<Button>("spinButton");
        Assert.That(spin.interactable, Is.True);
        Directory.CreateDirectory("Artifacts/GeneratedQA/Missions");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Missions/slot-neon-ready.png");
        yield return new WaitForSecondsRealtime(.15f);
        spin.onClick.Invoke();
        Assert.That(Read<bool>("spinning"), Is.True);
        Assert.That(spin.interactable, Is.False);
        int paidBalance = currency.TotalGold;
        var outcome = OrbitalSlotMachine.Pending;
        spin.onClick.Invoke();
        Assert.That(currency.TotalGold, Is.EqualTo(paidBalance), "No second payment during a stopped or spinning reel.");
        yield return CoreTestSupport.Await(() => !Read<bool>("spinning"));
        Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(outcome));
        yield return new WaitForSecondsRealtime(.25f);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Missions/slot-neon-result.png");
        yield return new WaitForSecondsRealtime(.15f);
        Read<Button>("closeButton").onClick.Invoke();
        Assert.That(panel.IsOpen, Is.False);
        Assert.That(currency.TotalGold, Is.EqualTo(paidBalance));
    }
    [Test]
    public void SurfaceMapRouteHeaderHasNoSubjectBadge()
    {
        var root=Load("UI/SurfaceMap/PF_RouteControls.prefab");
        Assert.That(Child(root,"Subject").gameObject.activeSelf,Is.False);
        Assert.That(Child(root,"Subject plate").gameObject.activeSelf,Is.False);
        Assert.That(Child(root,"Route title").gameObject.activeSelf,Is.True);
    }
}
#endif
