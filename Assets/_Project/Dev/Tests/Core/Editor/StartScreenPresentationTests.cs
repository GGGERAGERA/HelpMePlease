#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class StartScreenPresentationTests
{
    [SetUp] public void PreservePreferences() => CoreTestSupport.PreservePreferences();
    [UnityTearDown] public IEnumerator Cleanup() => CoreTestSupport.CleanupPlayMode();

    private const string ScenePath = "Assets/_Project/Scenes/MainBuild/StartScreen.unity";
    private static Type PresentationType => typeof(StartScreenController).Assembly.GetType("StartScreenAtmosphere");

    [Test]
    public void ProductionPanelsAndLoadingDoNotUseDecorativeStripes()
    {
        const string striped = "Assets/_Project/art/UI/Workshop42/Console/Dock.png";
        var roots = new[] {
            "Assets/_Project/Scenes/MainBuild/MainMenu.unity",
            "Assets/_Project/prefabs/Bunker/Missions/PF_MissionPanel.prefab",
            "Assets/_Project/prefabs/UI/Authored/DeathResultWindow.prefab",
            "Assets/_Project/prefabs/UI/Constructor/PF_StockItem.prefab",
            "Assets/_Project/prefabs/UI/HUD/PF_CombatHUD.prefab",
            "Assets/_Project/prefabs/UI/SettingsPanel/SettingsPanel.prefab",
            "Assets/_Project/prefabs/UI/StartScreen/PF_TitlePanel.prefab",
            "Assets/_Project/prefabs/UI/SurfaceMap/PF_BunkerNotifications.prefab"
        };
        foreach (var root in roots)
            Assert.That(AssetDatabase.GetDependencies(root, true), Does.Not.Contain(striped), root);
        var overlay = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/SceneTransitionOverlay.prefab");
        foreach (var item in overlay.GetComponentsInChildren<Transform>(true).Where(t =>
            t.name == "Panel seam" || t.name == "Connection scan" || t.name == "Connection indicator"))
            Assert.That(item.gameObject.activeSelf, Is.False, item.name);
        Assert.That(overlay.GetComponentInChildren<SceneTransitionView>(true), Is.Not.Null);
    }

    [Test]
    public void MenuHasStaticPixelCyrillicAndSharedButtonPrefab()
    {
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/_Project/Fonts/Subject42 Menu Pixel.asset");
        Assert.That(font, Is.Not.Null, "Menu needs its own static pixel atlas, including Cyrillic");
        Assert.That(font.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Static));
        Assert.That(font.fallbackFontAssetTable, Is.Empty);
        Assert.That(font.atlasTexture.filterMode, Is.EqualTo(FilterMode.Point));
        foreach (char c in "SUBJECT#42НАЧАТЬНАСТРОЙКИВЫХОДСТАТУС СУБЪЕКТА: АКТИВЕН")
            Assert.That(font.HasCharacter((int)c), Is.True, c.ToString());
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            var controller = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<StartScreenController>(true)).Single();
            var data = new SerializedObject(controller);
            var title = controller.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(x => x.name == "Subject42 title");
            Assert.That(title, Is.Not.Null, "Native pixel typography replaces the beige factory plate.");
            Assert.That(title.font, Is.SameAs(font));
            Assert.That(title.text, Does.Contain("SUBJECT"));
            Assert.That(title.raycastTarget, Is.False);
            var lore = data.FindProperty("loreText");
            Assert.That(lore, Is.Not.Null, "First start needs a short authored lore overlay.");
            Assert.That(lore.objectReferenceValue, Is.Not.Null);
            foreach (string field in new[] { "beginButton", "settingsButton", "exitButton" })
            {
                var button = (Button)data.FindProperty(field).objectReferenceValue;
                Assert.That(PrefabUtility.IsPartOfPrefabInstance(button), Is.True, field);
                Assert.That(button.GetComponentInChildren<TMP_Text>().font, Is.EqualTo(font));
                Assert.That(button.GetComponent<Animator>(), Is.Null, "Menu buttons must not inherit bouncing reward animation");
            }
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    [Test]
    public void NeonModalSurfacesReuseDarkDockAndRewardRim()
    {
        var settings = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/SettingsPanel/SettingsPanel.prefab");
        var settingsFrame = settings.GetComponentsInChildren<Image>(true).Single(x => x.name == "NeonFrame");
        Assert.That(settingsFrame.raycastTarget, Is.False);
        Assert.That(settingsFrame.fillCenter, Is.False);
        var card = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/_UpdateUI/PF_UpgradeCard.prefab");
        var title = card.GetComponentsInChildren<Image>(true).Single(x => x.name == "Title");
        var rim = card.GetComponentsInChildren<Image>(true).Single(x => x.name == "RarityGlow");
        var iconFrame = card.GetComponentsInChildren<Image>(true).Single(x => x.name == "IconImageOutline");
        Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(rim.sprite, out string guid, out long spriteId), Is.True);
        Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"), "Reuse the original icon atlas, not a workshop rim.");
        Assert.That(spriteId, Is.EqualTo(5226088587699745793L));
        Assert.That(rim.type, Is.EqualTo(Image.Type.Sliced));
        Assert.That(title.sprite, Is.SameAs(rim.sprite));
        Assert.That(settingsFrame.sprite, Is.SameAs(rim.sprite));
        var death = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/UI/Authored/DeathResultWindow.prefab");
        var deathFrame = death.GetComponentsInChildren<Image>(true).Single(x => x.name == "NeonFrame");
        Assert.That(deathFrame.sprite, Is.SameAs(rim.sprite));
        Assert.That(deathFrame.raycastTarget, Is.False);
        Assert.That(deathFrame.fillCenter, Is.False);
        Assert.That(iconFrame.sprite, Is.SameAs(rim.sprite));
        Assert.That(card.GetComponentsInChildren<Transform>(true).Single(x => x.name == "OutlineMask").gameObject.activeSelf, Is.False, "No moving rarity stripes.");
        Assert.That(rim.raycastTarget, Is.False);
        Assert.That(title.color.grayscale, Is.LessThan(.25f));
        Assert.That(card.GetComponentsInChildren<TMP_Text>(true).Single(x => x.name == "TitleText").color.grayscale, Is.GreaterThan(.75f));
        Assert.That(card.GetComponentsInChildren<TMP_Text>(true).Single(x => x.name == "DescriptionText").color.grayscale, Is.GreaterThan(.55f));
        var style = AssetDatabase.LoadAssetAtPath<RewardCardVisualPreset>("Assets/_Project/prefabs/UI/_UpdateUI/RewardVisuals/CompactRig.asset");
        Assert.That((Color32)style.states.highlightedColor, Is.EqualTo(Subject42UITheme.Cyan));
        Assert.That(style.states.normalColor.g - style.states.normalColor.r, Is.GreaterThan(.20f));
        Assert.That(style.states.highlightedColor.grayscale, Is.GreaterThan(style.states.normalColor.grayscale + .10f));
    }

    [Test]
    public void ProductionActionsUseOneNeonButtonStyle()
    {
        var paths = new[] {
            ("UI/SettingsPanel/SettingsPanel.prefab", "BackButton"),
            ("UI/Stations/CharacterSelectionWindow.prefab", "BackButton"),
            ("UI/Stations/CharacterSelectionWindow.prefab", "UpgradeStationButton"),
            ("Bunker/Missions/PF_MissionPanel.prefab", "Leave"),
            ("UI/SurfaceMap/PF_SurfaceMap.prefab", "Launch"),
            ("UI/StartScreen/PF_TitleButton.prefab", "PF_TitleButton"),
            ("UI/Authored/DeathResultWindow.prefab", "BackButton"),
            ("UI/Authored/DeathResultWindow.prefab", "PrimaryActionButton"),
            ("UI/Stations/OrbitalSlotPanel.prefab", "Close")
        };
        var mint = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/art/UI/Workshop42/Console/Mint.png");
        Assert.That(mint, Is.Not.Null);
        foreach (var (path, name) in paths)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/" + path);
            var button = asset.GetComponentsInChildren<Button>(true).Single(x => x.name == name);
            Assert.That(button, Is.TypeOf<PixelMenuButton>(), path + "/" + name);
            if (path == "UI/Stations/CharacterSelectionWindow.prefab" || path == "UI/SurfaceMap/PF_SurfaceMap.prefab" || path == "UI/SettingsPanel/SettingsPanel.prefab" || path == "UI/Authored/DeathResultWindow.prefab" || path == "UI/StartScreen/PF_TitleButton.prefab" || path == "Bunker/Missions/PF_MissionPanel.prefab" || path == "UI/Stations/OrbitalSlotPanel.prefab")
            {
                Assert.That(button.transition, Is.EqualTo(Selectable.Transition.ColorTint));
                Assert.That(button.colors.highlightedColor.grayscale,
                    Is.GreaterThan(button.colors.normalColor.grayscale + .3f));
                continue;
            }
            Assert.That(button.transition, Is.EqualTo(Selectable.Transition.SpriteSwap));
            Assert.That(button.spriteState.highlightedSprite, Is.SameAs(mint));
            Assert.That(button.spriteState.selectedSprite, Is.SameAs(mint));
            Assert.That(button.spriteState.disabledSprite, Is.Not.SameAs(mint));
        }
    }

    [Test]
    public void DeathButtonsUseOriginalFillInBothAuthoredAndGameplayPrefabs()
    {
        foreach (var path in new[] { "UI/Authored/DeathResultWindow.prefab", "UI/HUD/GameplayHUD.prefab", "UI/HUD/PF_CombatHUD.prefab" })
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/" + path);
            var death = asset.GetComponentsInChildren<Transform>(true).Single(x => x.name == "DeathResultWindow");
            foreach (var button in death.GetComponentsInChildren<Button>(true))
            {
                var face = (Image)button.targetGraphic;
                Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(face.sprite, out string guid, out long spriteId), Is.True);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(face, out string faceGuid, out long faceId);
                Debug.Log($"Death prefab face {path}/{button.name}: {face.sprite.name}, {guid}, {spriteId}; face {faceGuid}/{faceId}");
                Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"), path + "/" + button.name);
                Assert.That(spriteId, Is.EqualTo(1787446774L));
            }
        }
    }
    [Test]
    public void SharedSettingsOfferWindowMode()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/_Project/prefabs/UI/SettingsPanel/SettingsPanel.prefab");
        var serialized = new SerializedObject(prefab.GetComponent<AudioSettingsPanel>());
        var property = serialized.FindProperty("windowModeDropdown");
        Assert.That(property, Is.Not.Null, "Shared settings must expose the screen mode control.");
        var dropdown = property.objectReferenceValue as TMP_Dropdown;
        Assert.That(dropdown, Is.Not.Null);
        Assert.That(dropdown.options.Count, Is.EqualTo(2));
    }

    private static void AssertWindowModeSelectionPersists(AudioSettingsPanel panel)
    {
        var dropdown = (TMP_Dropdown)new SerializedObject(panel)
            .FindProperty("windowModeDropdown").objectReferenceValue;
        const string key = "display.fullscreen";
        bool existed = PlayerPrefs.HasKey(key);
        int saved = PlayerPrefs.GetInt(key);
        try
        {
            dropdown.SetValueWithoutNotify(0);
            dropdown.value = 1;
            Assert.That(PlayerPrefs.GetInt(key), Is.EqualTo(1));
            dropdown.value = 0;
            Assert.That(PlayerPrefs.GetInt(key), Is.Zero);
            Assert.That(dropdown.options[1].text,
                Is.EqualTo(LocalizationService.Instance.Get("settings.fullscreen")));
        }
        finally
        {
            if (existed) PlayerPrefs.SetInt(key, saved);
            else PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
        }
    }

    [Test]
    public void BackgroundIsAuthoredAndDoesNotInterceptButtons()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            Assert.That(PresentationType, Is.Not.Null, "Missing capsule atmosphere component");
            var effect = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren(PresentationType, true)).Single();
            var image = effect.GetComponent<Image>();
            Assert.That(image.sprite, Is.Not.Null);
            Assert.That(image.raycastTarget, Is.False);
            Assert.That(image.sprite.texture.width, Is.GreaterThan(1000));
            var hand = (Image)new SerializedObject(effect).FindProperty("hand").objectReferenceValue;
            Assert.That(hand, Is.Not.Null, "Hand must be authored in the existing scene");
            Assert.That(hand.color.a, Is.Zero);
            Assert.That(hand.raycastTarget, Is.False);
            Assert.That(hand.sprite, Is.Not.Null);
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(hand.sprite));
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(importer.mipmapEnabled, Is.False);
            Assert.That(importer.DoesSourceTextureHaveAlpha(), Is.True);
            var audio = AssetDatabase.LoadAssetAtPath<AudioCatalog>("Assets/_Project/Data/Audio/VerticalSliceAudioCatalog.asset");
            foreach (var cue in new[] { AudioCueId.CapsuleGlassTap, AudioCueId.CapsuleBodyResonance,
                AudioCueId.CapsuleGlassBreak, AudioCueId.StartScreenMusic })
            {
                Assert.That(audio.TryGet(cue, out var definition), Is.True, cue.ToString());
                Assert.That(definition.TryGetRandomClip(out _), Is.True, cue.ToString());
            }
            var controller = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<StartScreenController>(true)).Single();
            var data = new SerializedObject(controller);
            foreach (var field in new[] { "beginButton", "settingsButton", "exitButton", "settings", "menu", "atmosphere", "loreText" })
                Assert.That(data.FindProperty(field).objectReferenceValue, Is.Not.Null, field);
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    [TestCase(1920, 1080)]
    [TestCase(1280, 720)]
    [TestCase(1024, 768)]
    [TestCase(2560, 1080)]
    public void BackgroundCoversViewportAtBothParallaxExtremes(int width, int height)
    {
        Assert.That(PresentationType, Is.Not.Null);
        var method = PresentationType.GetMethod("CalculateCoverSize", BindingFlags.Public | BindingFlags.Static);
        var size = (Vector2)method.Invoke(null, new object[] { new Vector2(width, height), 16f / 9f, new Vector2(39, 21) });
        Assert.That(size.x, Is.GreaterThanOrEqualTo(width + 78));
        Assert.That(size.y, Is.GreaterThanOrEqualTo(height + 42));
        Assert.That(size.x / size.y, Is.EqualTo(16f / 9f).Within(.001));
    }

    [UnityTest]
    public IEnumerator SettingsCloseRestoresMenuAndStartLoadsBunker()
    {
        EditorSceneManager.OpenScene(ScenePath);
        EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.GameView")).Show();
        yield return new EnterPlayMode();
        // Create captured callbacks after the domain reload performed by EnterPlayMode.
        yield return VerifyActiveStartScreen();
    }

    private static IEnumerator VerifyActiveStartScreen()
    {
        yield return null;
        var controller = Object.FindFirstObjectByType<StartScreenController>();
        Assert.That(controller, Is.Not.Null);
        var menuLoops = AudioService.Instance.GetComponentsInChildren<AudioSource>()
            .Where(x => x.isPlaying && x.loop).ToArray();
        Assert.That(menuLoops.Length, Is.EqualTo(1), "Start screen must own one atmospheric loop");
        Assert.That(menuLoops[0].clip, Is.Not.Null);
        CollectionAssert.Contains(new[] { "Life Support Loop", "Life Support Loop_2" }, menuLoops[0].clip.name);
        AudioClip firstMenuTrack = menuLoops[0].clip;
        var serviceData = new SerializedObject(AudioService.Instance);
        var originalCatalog = (AudioCatalog)serviceData.FindProperty("catalog").objectReferenceValue;
        var catalogData = new SerializedObject(originalCatalog);
        var menuCue = MenuCue(catalogData);
        var configuredClips = menuCue.FindPropertyRelative("clips");
        Assert.That(configuredClips.arraySize, Is.EqualTo(2));
        var secondMenuTrack = Enumerable.Range(0, configuredClips.arraySize)
            .Select(i => (AudioClip)configuredClips.GetArrayElementAtIndex(i).objectReferenceValue)
            .Single(x => x != firstMenuTrack);
        Assert.That(menuCue.FindPropertyRelative("category").intValue, Is.EqualTo((int)AudioCategory.Music));
        Assert.That(menuCue.FindPropertyRelative("loop").boolValue, Is.True);
        var data = new SerializedObject(controller);
        var settings = (AudioSettingsPanel)data.FindProperty("settings").objectReferenceValue;
        var menu = (CanvasGroup)data.FindProperty("menu").objectReferenceValue;
        var settingsButton = (Button)data.FindProperty("settingsButton").objectReferenceValue;
        var beginButton = (Button)data.FindProperty("beginButton").objectReferenceValue;
        var exitButton = (Button)data.FindProperty("exitButton").objectReferenceValue;
        System.IO.Directory.CreateDirectory("Artifacts/GeneratedQA/StartScreen");
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        yield return VerifyMenuPresentation(menu, beginButton, settingsButton, exitButton);
        yield return null;
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-clear.png");
        yield return new WaitForSecondsRealtime(.4f);
        AssertReachable(beginButton);
        AssertReachable(settingsButton);
        settingsButton.OnSubmit(new BaseEventData(EventSystem.current));
        Assert.That(settings.IsOpen, Is.True);
        Assert.That(menu.interactable, Is.False);
        AssertWindowModeSelectionPersists(settings);
        yield return null;
        var backButton = settings.GetComponentsInChildren<Button>(true).Single(x => x.name == "BackButton");
        var backFace = (Image)backButton.targetGraphic;
        backButton.OnPointerEnter(new PointerEventData(EventSystem.current));
        yield return new WaitForSecondsRealtime(.15f);
        Assert.That(backButton.transition, Is.EqualTo(Selectable.Transition.ColorTint));
        Assert.That(backFace.canvasRenderer.GetColor().grayscale, Is.GreaterThan(backButton.colors.normalColor.grayscale + .3f));
        var backLabel = backButton.GetComponentInChildren<TMP_Text>();
        Assert.That(backLabel.canvasRenderer.GetColor().grayscale, Is.LessThan(.3f), "Bright hover needs dark legible text.");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-settings-hover.png");
        yield return new WaitForSecondsRealtime(.2f);
        backButton.OnPointerExit(new PointerEventData(EventSystem.current));
        yield return null;
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-settings.png");
        yield return new WaitForSecondsRealtime(.4f);
        settings.Close();
        Assert.That(menuLoops[0].clip, Is.EqualTo(firstMenuTrack), "Track must remain selected while in menu");
        Assert.That(menu.interactable, Is.True);
        Assert.That(settings.IsOpen, Is.False);
        var fog = Object.FindObjectsByType<RawImage>(FindObjectsSortMode.None).Single(x => x.name == "Capsule condensation");
        Assert.That(fog.raycastTarget, Is.False);
        var atmosphere = fog.GetComponentInParent(PresentationType);
        var nextBreath = PresentationType.GetField("nextCondensation", BindingFlags.Instance | BindingFlags.NonPublic);
        nextBreath.SetValue(atmosphere, Time.unscaledTime - 3f);
        float previousTimeScale = Time.timeScale;
        Time.timeScale = 0;
        yield return null;
        yield return null;
        Assert.That(fog.color.a, Is.GreaterThan(.1f), "Condensation must animate even while time is paused");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-condensation.png");
        yield return new WaitForSecondsRealtime(.4f);
        nextBreath.SetValue(atmosphere, Time.unscaledTime - 10f);
        yield return null;
        yield return null;
        Assert.That(fog.color.a, Is.Zero, "Glass must clear between breaths");
        Time.timeScale = previousTimeScale;
        PlayerPrefs.DeleteKey(BunkerIntroController.ViewedPreferenceKey);
        var capsuleCues = new System.Collections.Generic.List<AudioCueId>();
        float contactAt = -1f;
        float glassAt = -1f;
        AudioSource breakSource = null;
        var transitionView = (SceneTransitionView)new SerializedObject(SceneTransitionOverlay.Instance)
            .FindProperty("view").objectReferenceValue;
        System.Action<AudioCueId> observeContact = cue =>
        {
            if (cue == AudioCueId.CapsuleGlassTap) contactAt = Time.realtimeSinceStartup;
            if (cue == AudioCueId.CapsuleGlassBreak)
            {
                glassAt = Time.realtimeSinceStartup;
                Assert.That(transitionView.Alpha, Is.EqualTo(1f), "Glass must break only at full black");
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("StartScreen"));
                var black = (Image)new SerializedObject(transitionView).FindProperty("cinematicBlackout").objectReferenceValue;
                Assert.That(black.enabled, Is.True);
                Assert.That(black.color, Is.EqualTo(Color.black));
                breakSource = AudioService.Instance.GetComponentsInChildren<AudioSource>()
                    .Single(x => x.isPlaying && x.clip != null && x.clip.name == "Broken_glass_window");
            }
        };
        AudioService.Instance.DebugCuePlayed += observeContact;
        AudioService.Instance.DebugCuePlayed += capsuleCues.Add;
        var mixer = (UnityEngine.Audio.AudioMixer)new SerializedObject(AudioSettingsService.Instance)
            .FindProperty("mixer").objectReferenceValue;
        Assert.That(mixer.GetFloat(AudioSettingsService.MasterVolumeParameter, out float masterBefore), Is.True);
        float beginningAt = Time.realtimeSinceStartup;
        beginButton.onClick.Invoke();
        Assert.That(menu.alpha, Is.Zero, "New game must immediately hide the menu");
        Assert.That(menu.interactable, Is.False);
        Assert.That(menu.blocksRaycasts, Is.False);
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False,
            "The hand must appear before the shared loading fade");
        beginButton.onClick.Invoke();
        controller.OpenSettings();
        Assert.That(settings.IsOpen, Is.False, "Starting cannot reopen settings");
        Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(.65f);
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("StartScreen"));
        var hand = Object.FindObjectsByType<Image>(FindObjectsSortMode.None)
            .Single(x => x.name == "Subject42 hand on glass");
        Assert.That(hand.color.a, Is.Zero, "Show context before the glass animation.");
        Assert.That(contactAt, Is.LessThan(0f));
        var loreText = (TMP_Text)data.FindProperty("loreText").objectReferenceValue;
        Assert.That(controller.StoryPage, Is.Zero);
        var story = GameObject.Find("OpeningStory");
        Assert.That(story.GetComponent<Image>().color, Is.EqualTo(Color.black));
        Assert.That(story.GetComponent<RectTransform>().anchorMax, Is.EqualTo(Vector2.one));
        var firstArtwork = story.transform.Find("StoryArtwork").GetComponent<Image>().sprite;
        Assert.That(firstArtwork, Is.Not.Null);
        Assert.That(story.GetComponentsInChildren<TMP_Text>().Any(x => x.text.Contains(LocalizationService.Instance.Get("intro.opening.bunker"))), Is.True);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/lore-first.png"); yield return null;
        yield return new WaitForSecondsRealtime(3f);
        Assert.That(controller.StoryPage, Is.Zero, "A story panel remains until player input.");
        controller.DebugAdvanceStory();
        yield return CoreTestSupport.Await(() => controller.StoryPage == 1);
        var secondArtwork = story.transform.Find("StoryArtwork").GetComponent<Image>().sprite;
        Assert.That(secondArtwork, Is.Not.Null);
        Assert.That(secondArtwork, Is.Not.SameAs(firstArtwork), "The consequence panel must contain distinct artwork.");
        Assert.That(secondArtwork.name, Is.EqualTo("Subject42BunkerSignal"));
        Assert.That(story.GetComponentsInChildren<TMP_Text>().Any(x => x.text.Contains(LocalizationService.Instance.Get("intro.opening.objective"))), Is.True);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/lore-objective.png"); yield return null;
        controller.DebugAdvanceStory();
        yield return CoreTestSupport.Await(() => hand.color.a > .95f);
        Assert.That(loreText.gameObject.activeSelf, Is.False);        Assert.That(hand.color.a, Is.GreaterThan(.95f));
        Assert.That(hand.raycastTarget, Is.False);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-hand.png");
        float deadline = Time.realtimeSinceStartup + 30;
        while (glassAt < 0f && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(glassAt - contactAt, Is.InRange(1.0f, 2.1f), "Hand contact and fade precede glass");
        Assert.That(contactAt - beginningAt, Is.GreaterThan(3f), "The glass animation follows the player-paced story.");
        CollectionAssert.AreEqual(new[] { AudioCueId.CapsuleGlassTap, AudioCueId.CapsuleBodyResonance,
            AudioCueId.CapsuleGlassBreak }, capsuleCues);
        AudioService.Instance.DebugCuePlayed -= capsuleCues.Add;
        AudioService.Instance.DebugCuePlayed -= observeContact;
        Assert.That(mixer.GetFloat(AudioSettingsService.MusicVolumeParameter, out float musicDb), Is.True);
        Assert.That(musicDb, Is.LessThanOrEqualTo(-79f), "Music must be silent at full black");
        Assert.That(mixer.GetFloat(AudioSettingsService.MasterVolumeParameter, out float masterDb), Is.True);
        Assert.That(masterDb, Is.EqualTo(masterBefore).Within(.01f), "Blackout must preserve the user's SFX/master gain");
        yield return new WaitForSecondsRealtime(1.8f);
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("StartScreen"), "Hold black before loading");
        Assert.That(transitionView.Alpha, Is.EqualTo(1f));
        while (SceneManager.GetActiveScene().name != RunEndService.BunkerSceneName && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(RunEndService.BunkerSceneName));
        Assert.That(PlayerPrefs.GetInt(BunkerIntroController.ViewedPreferenceKey), Is.EqualTo(1), "Lore is remembered after first start.");
        Assert.That(Time.realtimeSinceStartup - glassAt, Is.GreaterThanOrEqualTo(2f));
        if (Time.realtimeSinceStartup - glassAt < 3.3f)
            Assert.That(breakSource.isPlaying, Is.True, "Persistent glass tail must survive unloading StartScreen");
        while (SceneTransitionOverlay.IsTransitioning && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(SceneTransitionOverlay.IsTransitioning, Is.False, "Loading overlay must release input");
        Assert.That(ProductionSceneComposition.Active.IsReady, Is.True);
        Assert.That(Time.timeScale, Is.EqualTo(1f));
        Assert.That(menuLoops[0].isPlaying, Is.False, "Menu music source must stop in the bunker");
        var player = PlayerRuntimeReference.CachedPlayer;
        var movement = player.GetComponent<CharacterMovement2D>();
        var camera = Object.FindFirstObjectByType<CameraFollow>();
        Assert.That(movement.enabled, Is.True);
        Assert.That(camera.enabled, Is.True);
        Assert.That(camera.target, Is.EqualTo(player.transform));
        Vector3 initialPosition = player.transform.position;
        movement.MovementIntent = () => Vector2.down;
        // This test is driven by the EditMode runner even after entering Play Mode.
        yield return new WaitForSecondsRealtime(.25f);
        movement.MovementIntent = () => Vector2.zero;
        Assert.That(Vector3.Distance(initialPosition, player.transform.position), Is.GreaterThan(.05f),
            "After awakening the actual bunker player must move");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/bunker-control.png");
        yield return new WaitForSecondsRealtime(1f);
        var bunkerLoops = AudioService.Instance.GetComponentsInChildren<AudioSource>()
            .Where(x => x.isPlaying && x.loop).ToArray();
        var pause = Object.FindFirstObjectByType<PauseMenuUI>();
        pause.Pause();
        Assert.That(pause.IsPaused, Is.True);
        pause.Resume();
        Assert.That(pause.IsPaused, Is.False);
        CollectionAssert.AreEquivalent(bunkerLoops, AudioService.Instance.GetComponentsInChildren<AudioSource>()
            .Where(x => x.isPlaying && x.loop).ToArray(), "Continue must retain the existing bunker background");
        int sourceCount = AudioService.Instance.GetComponentsInChildren<AudioSource>().Length;
        // A runtime clone exercises each playlist variant without changing the authored asset.
        var testCatalog = Object.Instantiate(originalCatalog);
        SetMenuPlaylist(testCatalog, secondMenuTrack);
        serviceData.Update();
        serviceData.FindProperty("catalog").objectReferenceValue = testCatalog;
        serviceData.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(SceneTransitionOverlay.Load("StartScreen"), Is.True);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "StartScreen" &&
            !SceneTransitionOverlay.IsTransitioning);
        controller = Object.FindFirstObjectByType<StartScreenController>();
        menu = (CanvasGroup)new SerializedObject(controller).FindProperty("menu").objectReferenceValue;
        Assert.That(menu.alpha, Is.EqualTo(1f));
        Assert.That(menu.interactable && menu.blocksRaycasts, Is.True);
        var returnLoops = AudioService.Instance.GetComponentsInChildren<AudioSource>()
            .Where(x => x.isPlaying && x.loop).ToArray();
        Assert.That(returnLoops.Length, Is.EqualTo(1), "Returning to menu must stop both music crossfade sources");
        Assert.That(returnLoops[0].clip, Is.EqualTo(secondMenuTrack), "Second configured track must also play");
        Assert.That(AudioService.Instance.GetComponentsInChildren<AudioSource>().Length, Is.EqualTo(sourceCount));
        Assert.That(returnLoops[0].volume, Is.GreaterThan(0f));
        controller.Begin();
        controller.Begin();
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
            !SceneTransitionOverlay.IsTransitioning);
        Assert.That(PlayerRuntimeReference.CachedPlayer.GetComponent<CharacterMovement2D>().enabled, Is.True);
        SetMenuPlaylist(testCatalog);
        Assert.That(SceneTransitionOverlay.Load("StartScreen"), Is.True);
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "StartScreen" &&
            !SceneTransitionOverlay.IsTransitioning);
        Assert.That(AudioService.Instance.GetComponentsInChildren<AudioSource>().Count(x => x.isPlaying && x.loop), Is.Zero,
            "Empty menu playlist must leave silence, including stopping the bunker background");
        Assert.That(AudioService.Instance.GetComponentsInChildren<AudioSource>().Length, Is.EqualTo(sourceCount));
        serviceData.Update();
        serviceData.FindProperty("catalog").objectReferenceValue = originalCatalog;
        serviceData.ApplyModifiedPropertiesWithoutUndo();
        Object.Destroy(testCatalog);
        // Shared cleanup unloads the bunker before persistent services are destroyed.
        // Exiting Play Mode directly destroys localization before the football HUD resets.
    }

    private static IEnumerator VerifyMenuPresentation(CanvasGroup menu, Button begin, Button settings, Button exit)
    {
        var effect = menu.GetComponentInParent<Canvas>().GetComponentInChildren<StartScreenAtmosphere>();
        // Keep the cursor outside the visual QA result: test the actual focus-loss return.
        PresentationType.GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(effect, new object[] { false });
        yield return new WaitForSecondsRealtime(1.5f);
        Assert.That(effect.GetComponent<RectTransform>().anchoredPosition.magnitude, Is.LessThan(1f));
        foreach (var dimensions in new[] { new Vector2Int(1920, 1080), new Vector2Int(1280, 720) })
        {
            SetGameViewSize(dimensions.x, dimensions.y);
            yield return new WaitForSecondsRealtime(.4f);
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(dimensions));
            Canvas.ForceUpdateCanvases();
            foreach (var label in menu.GetComponentsInChildren<TMP_Text>())
            {
                label.ForceMeshUpdate();
                Assert.That(label.isTextOverflowing, Is.False, label.text);
                for (int i = 0; i < label.textInfo.characterCount; i++)
                {
                    var glyph = label.textInfo.characterInfo[i];
                    if (!char.IsWhiteSpace(glyph.character))
                        Assert.That(glyph.fontAsset, Is.EqualTo(label.font), "No smooth fallback: " + label.text);
                }
            }
            ScreenCapture.CaptureScreenshot($"Artifacts/GeneratedQA/StartScreen/menu-{dimensions.x}.png");
            yield return new WaitForSecondsRealtime(.2f);
        }
        SetGameViewSize(1920, 1080);
        yield return new WaitForSecondsRealtime(.3f);
        AssertReachable(exit);
        EventSystem.current.SetSelectedGameObject(begin.gameObject);
        ExecuteEvents.Execute(begin.gameObject, new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down }, ExecuteEvents.moveHandler);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(settings.gameObject));
        ExecuteEvents.Execute(settings.gameObject, new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down }, ExecuteEvents.moveHandler);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(exit.gameObject));
        Assert.That(menu.GetComponentsInChildren<Transform>(true).Any(x => x.name == "Ambient signal"), Is.False);
        foreach (var button in new[] { begin, settings, exit })
        {
            Assert.That(button.transition, Is.EqualTo(Selectable.Transition.ColorTint));
            var image = (Image)button.targetGraphic;
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(image.sprite, out string guid, out long spriteId), Is.True);
            Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"));
            Assert.That(spriteId, Is.EqualTo(1787446774L));
        }
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        settings.OnPointerEnter(pointer);
        yield return new WaitForSecondsRealtime(.15f);
        Assert.That(settings.targetGraphic.canvasRenderer.GetColor().grayscale, Is.GreaterThan(settings.colors.normalColor.grayscale + .3f));
        Assert.That(settings.GetComponentInChildren<TMP_Text>().canvasRenderer.GetColor().grayscale, Is.LessThan(.3f));
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-hover.png");
        yield return new WaitForSecondsRealtime(.15f);
        settings.OnPointerExit(pointer);
        begin.OnPointerEnter(pointer);
        begin.OnPointerDown(pointer);
        var face = (RectTransform)new SerializedObject(begin).FindProperty("face").objectReferenceValue;
        Assert.That(face.anchoredPosition, Is.EqualTo(new Vector2(0, -3)));
        Assert.That(begin.transform.localScale, Is.EqualTo(Vector3.one));
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-pressed.png");
        yield return new WaitForSecondsRealtime(.2f);
        begin.OnPointerUp(pointer);
        begin.OnPointerExit(pointer);
        Assert.That(face.anchoredPosition, Is.EqualTo(Vector2.zero));
        begin.interactable = false;
        yield return new WaitForSecondsRealtime(.2f);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/StartScreen/menu-disabled.png");
        yield return new WaitForSecondsRealtime(.2f);
        begin.interactable = true;
        begin.Select();
        foreach (var offset in new[] { new Vector2(27, 15), new Vector2(-27, -15) })
        {
            effect.enabled = false;
            effect.GetComponent<RectTransform>().anchoredPosition = offset;
            Canvas.ForceUpdateCanvases();
            ScreenCapture.CaptureScreenshot($"Artifacts/GeneratedQA/StartScreen/parallax-{(offset.x > 0 ? "right" : "left")}.png");
            yield return new WaitForSecondsRealtime(.2f);
        }
        effect.enabled = true;
        yield return null;
    }

    internal static void SetGameViewSize(int width, int height)
    {
        var assembly = typeof(Editor).Assembly;
        var sizesType = assembly.GetType("UnityEditor.GameViewSizes");
        var sizes = typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null);
        var group = sizesType.GetMethod("GetGroup").Invoke(sizes, new object[] { 0 });
        var groupType = group.GetType();
        int count = (int)groupType.GetMethod("GetTotalCount").Invoke(group, null), index = -1;
        for (int i = 0; i < count; i++)
        {
            var size = groupType.GetMethod("GetGameViewSize").Invoke(group, new object[] { i });
            if ((int)size.GetType().GetProperty("width").GetValue(size) == width &&
                (int)size.GetType().GetProperty("height").GetValue(size) == height) { index = i; break; }
        }
        if (index < 0)
        {
            var mode = Enum.ToObject(assembly.GetType("UnityEditor.GameViewSizeType"), 1);
            var size = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize"),
                new object[] { mode, width, height, $"StartScreen QA {width}" });
            groupType.GetMethod("AddCustomSize").Invoke(group, new[] { size });
            index = count;
        }
        var view = EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
        view.GetType().GetProperty("selectedSizeIndex").SetValue(view, index);
        view.Show();
    }

    [UnityTest]
    public IEnumerator ExitButtonLeavesPlayMode()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new EnterPlayMode();
        yield return null;
        var controller = Object.FindFirstObjectByType<StartScreenController>();
        var exit = (Button)new SerializedObject(controller).FindProperty("exitButton").objectReferenceValue;
        exit.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
        yield return null;
        Assert.That(EditorApplication.isPlaying, Is.False);
    }

    private static SerializedProperty MenuCue(SerializedObject catalog)
    {
        var cues = catalog.FindProperty("cues");
        return Enumerable.Range(0, cues.arraySize).Select(i => cues.GetArrayElementAtIndex(i))
            .Single(x => x.FindPropertyRelative("id").intValue == (int)AudioCueId.StartScreenMusic);
    }

    private static void SetMenuPlaylist(AudioCatalog catalog, params AudioClip[] clips)
    {
        var data = new SerializedObject(catalog);
        var playlist = MenuCue(data).FindPropertyRelative("clips");
        playlist.arraySize = clips.Length;
        for (int i = 0; i < clips.Length; i++) playlist.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void AssertReachable(Button button)
    {
        var pointer = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(null, button.transform.position)
        };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        Assert.That(hits.Count, Is.GreaterThan(0), button.name);
        Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.EqualTo(button),
            "Background or decoration intercepted " + button.name);
    }
}
#endif
