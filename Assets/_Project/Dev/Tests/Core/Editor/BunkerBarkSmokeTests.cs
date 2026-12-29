#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using Subject42.Combat.Telekinetic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public sealed class BunkerBarkSmokeTests
{
    public const string Output = "Artifacts/GeneratedQA/BunkerBarks";
    private const string Running = "Subject42.BunkerBarks.Tests";
    private const string AnyRun = "Subject42.Verification.AnyRunActive";

    static BunkerBarkSmokeTests()
    {
        ScriptableObject.CreateInstance<TestRunnerApi>().RegisterCallbacks(new Results());
        EditorApplication.update += () =>
        {
            string request = Output + "/run-tests.request";
            if (!File.Exists(request) || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(AnyRun, false)) return;
            bool layoutOnly = File.ReadAllText(request).Trim() == "layout-only";
            File.Delete(request);
            SessionState.SetBool(Running, true);
            SessionState.SetBool(AnyRun, true);
            ScriptableObject.CreateInstance<TestRunnerApi>().Execute(new ExecutionSettings(new Filter
            { testMode = UnityEditor.TestTools.TestRunner.Api.TestMode.EditMode,
                testNames = new[] { layoutOnly ? nameof(BunkerBarkSmokeTests) + "." + nameof(MainMenuHasAuthoredBarksAndRealRoomTriggers) : nameof(BunkerBarkSmokeTests) } }));
        };
    }

    [Test]
    public void MainMenuHasAuthoredBarksAndRealRoomTriggers()
    {
        var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/MainMenu.unity");
        var components = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(c => c != null).ToArray();
        Assert.That(components.Count(c => c.GetType().Name == "BunkerAmbientBarks"), Is.EqualTo(1), "MainMenu needs an authored ambient bark controller.");
        Assert.That(components.Count(c => c.GetType().Name == "BunkerBarkRoomTrigger"), Is.GreaterThanOrEqualTo(3));
        var barks = components.OfType<BunkerAmbientBarks>().Single();
        var data = new SerializedObject(barks);
        foreach (string property in new[] { "player", "view", "panels" })
            Assert.That(data.FindProperty(property).objectReferenceValue, Is.Not.Null, property);
        Assert.That(data.FindProperty("lines").arraySize, Is.InRange(10, 15));
        Assert.That(data.FindProperty("wordsPerMinute"), Is.Not.Null, "Speech pace must be editable in Inspector.");
        Assert.That(data.FindProperty("wordsPerMinute").floatValue, Is.EqualTo(95f));
        var authoredView = (BunkerBarkView)data.FindProperty("view").objectReferenceValue;
        var viewData = new SerializedObject(authoredView);
        Assert.That(viewData.FindProperty("headGap").floatValue, Is.GreaterThanOrEqualTo(24f));
        Assert.That(((TMP_Text)viewData.FindProperty("label").objectReferenceValue).font.name, Is.EqualTo("Subject42 Menu Pixel"));
        Assert.That(data.FindProperty("blockingInterfaces").arraySize, Is.GreaterThanOrEqualTo(2));
        var zones = components.OfType<BunkerBarkRoomTrigger>().Select(t => t.GetComponent<BoxCollider2D>()).ToArray();
        foreach (var zone in zones) Assert.That(zone.isTrigger, Is.True);
        for (int i = 0; i < zones.Length; i++)
            for (int j = i + 1; j < zones.Length; j++)
                Assert.That(zones[i].bounds.Intersects(zones[j].bounds), Is.False, "Room triggers must not overlap.");
    }

    [TestCase(RunEndReason.Victory, 5, TelekineticPart.Pistol, 3, "pistol")]
    [TestCase(RunEndReason.Victory, 5, TelekineticPart.Shotgun, 3, "shotgun")]
    [TestCase(RunEndReason.Victory, 5, TelekineticPart.Sniper, 3, "sniper")]
    [TestCase(RunEndReason.Victory, 5, TelekineticPart.Sniper, 2, "victory")]
    [TestCase(RunEndReason.PlayerDied, 5, TelekineticPart.Pistol, 3, "late")]
    [TestCase(RunEndReason.PlayerDied, 2, TelekineticPart.Pistol, 3, "retry")]
    [TestCase(RunEndReason.ReturnedToBunker, 1, TelekineticPart.Sniper, 3, "home")]
    public void IskraRecognizesOutcomeAndInstalledGun(RunEndReason reason, int sector, TelekineticPart gun, int grade, string expected)
    {
        var summary = new RunSummary(reason, 0, 0, 0, 0) {
            SectorNumber = sector, Parts = new[] { TelekineticPart.DMG, gun }, Grades = new[] { 3, grade }
        };
        var pick = typeof(BunkerNpcResident).GetMethod("RangeReaction",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.That(pick.Invoke(null, new object[] { summary }), Is.EqualTo(expected));
        if (reason != RunEndReason.Victory) return;
        summary.Grades = null;
        Assert.That(pick.Invoke(null, new object[] { summary }), Is.EqualTo("victory"));
    }

    [UnityTest, Timeout(120000)] public IEnumerator AuthoredResidentsSpeakNearPlayerAndRespectProgressAndPanels()
    {
        BunkerDebugTools.SetGameView1600();
        PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return new EnterPlayMode();
        yield return CoreTestSupport.LoadBunker();
        yield return ExerciseResidents();
        yield return new ExitPlayMode();
        if (PlayerPrefs.IsSandboxActive) PlayerPrefs.EndSandbox();
    }

    private static IEnumerator ExerciseResidents()
    {
        var residents = Object.FindObjectsByType<BunkerNpcResident>(FindObjectsSortMode.None);
        Assert.That(residents.Select(r=>r.ResidentId), Does.Contain("iskra").And.Contain("klyuch").And.Contain("drunkard"));
        var iskra = residents.Single(r=>r.ResidentId=="iskra");
        var drunkard = residents.Single(r=>r.ResidentId=="drunkard");
        var floor = GameObject.Find("Trial - Floor").GetComponent<UnityEngine.Tilemaps.Tilemap>();
        Assert.That(floor.HasTile(floor.WorldToCell(iskra.transform.position)), Is.True, "Technician stands on the actual bunker floor, not the old black transit void.");
        Assert.That(iskra.GetComponent<SpriteRenderer>().bounds.size.y, Is.GreaterThan(1.8f), "Resident matches the authored hero's scale.");
        var barks = BunkerAmbientBarks.Instance;
        var body = barks.Player.GetComponent<Rigidbody2D>();
        body.constraints = RigidbodyConstraints2D.FreezeAll;
        var panels = BunkerContext.Instance.Panels;
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        // Feed only the scene's copy. The route tests verify its source for all three outcomes.
        var result = new RunSummary(RunEndReason.Victory, 5, 80, 240, 100) {
            Parts = new[] { TelekineticPart.Pistol }, Grades = new[] { 3 }
        };
        typeof(BunkerContext).GetField("ReturnSummary", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance).SetValue(BunkerContext.Instance, result);
        panels.OpenSettings();
        barks.Player.position = iskra.transform.position + Vector3.right; body.position = barks.Player.position; Physics2D.SyncTransforms();
        yield return null; yield return null;
        Assert.That(iskra.HasSeenIntro, Is.False, "A blocked bubble cannot consume the conversation.");
        panels.CloseAll(false);
        var expected = LocalizationService.Instance.Get("npc.iskra.pistol");
        yield return CoreTestSupport.Await(() => barks.CurrentText == expected);
        var reaction = CompactHudTestData.Get<TMP_Text>(Read<BunkerBarkView>(barks, "view"), "label");
        yield return CoreTestSupport.Await(() => reaction.maxVisibleCharacters >= reaction.textInfo.characterCount);
        Assert.That(reaction.isTextTruncated, Is.False);
        Assert.That(iskra.HasSeenIntro || iskra.HasSeenProgress, Is.False);
        Directory.CreateDirectory(Output);
        ScreenCapture.CaptureScreenshot(Output + "/resident-return.png");
        yield return new WaitForSecondsRealtime(.15f);
        barks.Player.position = iskra.transform.position + Vector3.right * 5;
        body.position = barks.Player.position;
        Physics2D.SyncTransforms();
        yield return null;
        yield return CoreTestSupport.Await(() => !barks.IsSpeaking);
        barks.Player.position = iskra.transform.position + Vector3.right;
        body.position = barks.Player.position;
        Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(()=>iskra.HasSeenIntro);
        Assert.That(barks.IsSpeaking, Is.True);
        Assert.That(barks.CurrentText, Is.EqualTo(LocalizationService.Instance.Get("npc.iskra.intro")));
        Assert.That(iskra.HasSeenProgress, Is.False);
        var view = Read<BunkerBarkView>(barks,"view");
        var label = CompactHudTestData.Get<TMP_Text>(view,"label");
        yield return CoreTestSupport.Await(()=>label.maxVisibleCharacters>=label.textInfo.characterCount);
        Directory.CreateDirectory(Output);
        Assert.That(label.isTextTruncated, Is.False);
        ScreenCapture.CaptureScreenshot(Output + "/resident-iskra.png"); yield return new WaitForSecondsRealtime(.15f);
        barks.Player.position = iskra.transform.position + Vector3.right*5; body.position = barks.Player.position; Physics2D.SyncTransforms(); yield return null;
        yield return CoreTestSupport.Await(()=>!barks.IsSpeaking);
        PlayerPrefs.SetInt(TrialProgression.BestKey,30); // the independently verified real trial result
        LocalizationService.Instance.SetLanguage(GameLanguage.English);
        foreach (var key in new[] { "home", "retry", "late", "pistol", "shotgun", "sniper", "victory" })
        {
            string localized = LocalizationService.Instance.Get("npc.iskra." + key);
            Assert.That(localized, Is.Not.Empty.And.Not.StartWith("npc."));
            Assert.That(localized.Any(ch => ch >= 'А' && ch <= 'я'), Is.False);
        }
        barks.Player.position = iskra.transform.position + Vector3.right; body.position = barks.Player.position; Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(()=>iskra.HasSeenProgress);
        Assert.That(barks.CurrentText, Is.EqualTo(LocalizationService.Instance.Get("npc.iskra.progress")));
        Assert.That(drunkard.HasSeenProgress, Is.False, "Trial record does not unlock surface conversation.");
        yield return CoreTestSupport.Await(()=>!barks.IsSpeaking);
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        barks.Player.position = drunkard.transform.position + Vector3.right; body.position = barks.Player.position; Physics2D.SyncTransforms();
        yield return CoreTestSupport.Await(()=>drunkard.HasSeenIntro);
        Assert.That(barks.CurrentText, Is.EqualTo(LocalizationService.Instance.Get("npc.drunkard.intro")));
        Assert.That(drunkard.HasSeenProgress, Is.False);
        yield return CoreTestSupport.Await(()=>label.maxVisibleCharacters>=label.textInfo.characterCount);
        ScreenCapture.CaptureScreenshot(Output + "/resident-drunkard.png"); yield return new WaitForSecondsRealtime(.15f);
    }

    [SetUp] public void Preserve() => CoreTestSupport.PreservePreferences();
    [UnityTearDown] public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        if (PlayerPrefs.IsSandboxActive) PlayerPrefs.EndSandbox();
        yield return CoreTestSupport.CleanupPlayMode();
    }

    [UnityTest]
    public IEnumerator BubbleRoomEntryEventAndMenuSmoke()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        yield return new EnterPlayMode();
        Application.runInBackground = true;
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        yield return CoreTestSupport.LoadBunker();
        // Allocate captured locals after EnterPlayMode's domain reload.
        yield return CheckLoadedBunker();
    }

    private static IEnumerator CheckLoadedBunker()
    {
        yield return null;
        var barks = Object.FindFirstObjectByType<BunkerAmbientBarks>();
        Assert.That(barks, Is.Not.Null);
        Assert.That(barks.IsBlocked, Is.False);
        var view = Object.FindFirstObjectByType<BunkerBarkView>(FindObjectsInactive.Include);
        Assert.That(view, Is.Not.Null, "Scene view component");
        Assert.That(view.gameObject.activeInHierarchy, Is.True, "Bark canvas must be active");
        var group = view.GetComponentInChildren<CanvasGroup>();
        var label = view.GetComponentInChildren<TMP_Text>();
        Assert.That(group, Is.Not.Null, "Pixel bubble CanvasGroup");
        Assert.That(barks.Player, Is.Not.Null, "Controlled player");
        var movement = barks.Player.GetComponent<CharacterMovement2D>();
        Assert.That(movement, Is.Not.Null, "Player movement component");
        Assert.That(movement.isActiveAndEnabled, Is.True);

        // Force only the test's timer; production Inspector stays at 60–120 s.
        Set(barks, "randomRemaining", 0f);
        yield return null;
        Assert.That(barks.IsSpeaking, Is.True);
        string random = barks.CurrentText;
        var trigger = Object.FindObjectsByType<BunkerBarkRoomTrigger>(FindObjectsSortMode.None).Single(t => t.RoomId == "chill");
        var zone = trigger.GetComponent<BoxCollider2D>();
        var body = barks.Player.GetComponent<Rigidbody2D>();
        body.position = FindOpenSpot(zone, barks.Player);
        Physics2D.SyncTransforms();
        yield return new WaitForFixedUpdate();
        yield return new WaitForFixedUpdate();
        yield return CoreTestSupport.Await(() => group.alpha > .95f);
        Assert.That(barks.CurrentText, Is.Not.EqualTo(random), "Physical entry must preempt a random line.");
        Assert.That(new[] { "Диван всё ещё на моей стороне.", "Можно просто посидеть. Без причины." }, Does.Contain(barks.CurrentText));
        Assert.That(group.alpha, Is.GreaterThan(.95f));
        Assert.That(barks.TryPlayEvent("story_reflection"), Is.False, "Room has priority.");
        Assert.That(barks.TryEnterRoom("chill"), Is.False, "No threshold spam.");
        Assert.That(Read<float>(barks, "randomRemaining"), Is.InRange(59f, 120f));
        int words = barks.CurrentText.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.That(Read<float>(barks, "revealDuration"), Is.EqualTo(words * 60f / 95f).Within(.001f));
        Assert.That(movement.isActiveAndEnabled, Is.True);
        Vector2 beforeMove = body.position;
        movement.MovementIntent = () => Vector2.right;
        for (int i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
        movement.MovementIntent = null;
        Assert.That(Vector2.Distance(beforeMove, body.position), Is.GreaterThan(.05f),
            $"Speech must allow movement: {beforeMove} -> {body.position}, speed={movement.speed}, step={Time.fixedDeltaTime}, simulated={body.simulated}.");
        yield return new WaitForSeconds(.8f);
        yield return null; // Speech presentation advances in LateUpdate, after the coroutine resumes.
        Assert.That(label.maxVisibleCharacters, Is.GreaterThan(0),
            $"elapsed={Read<float>(barks, "elapsed")}, reveal={Read<float>(barks, "revealDuration")}, cached characters={typeof(BunkerBarkView).GetField("characterCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(view)}, TMP characters={label.textInfo.characterCount}, active={label.isActiveAndEnabled}, text={label.text}");
        Assert.That(label.maxVisibleCharacters, Is.LessThan(label.textInfo.characterCount), "Speech must still be typing slowly, not reveal the whole sentence at once.");
        var bubble = group.GetComponent<RectTransform>();
        var corners = new Vector3[4]; bubble.GetWorldCorners(corners);
        float head = movement.VisualRoot.GetComponentsInChildren<SpriteRenderer>()
            .Where(s => s.enabled && s.gameObject.activeInHierarchy && !s.forceRenderingOff).Max(s => s.bounds.max.y);
        Assert.That(corners[0].y, Is.GreaterThan(Camera.main.WorldToScreenPoint(new Vector3(body.position.x, head, 0f)).y + 8f), "Keep the frame and tail clear of the speaker's head.");
        Directory.CreateDirectory(Output);
        yield return null;
        ScreenCapture.CaptureScreenshot(Output + "/room.png");
        yield return CoreTestSupport.Await(() => label.maxVisibleCharacters >= label.textInfo.characterCount);
        Assert.That(barks.IsSpeaking, Is.True, "Keep the complete sentence on screen for reading.");
        Assert.That(label.isTextTruncated, Is.False);
        ScreenCapture.CaptureScreenshot(Output + "/room-complete.png");
        yield return new WaitForSecondsRealtime(.15f);
        yield return CoreTestSupport.Await(() => !barks.IsSpeaking);
        Assert.That(barks.IsSpeaking, Is.False, "Finish only after the whole sentence and its reading hold.");
        Assert.That(group.alpha, Is.Zero);

        Assert.That(barks.TryPlayEvent("story_reflection"), Is.True);
        yield return CoreTestSupport.Await(() => group.alpha > .95f);
        Assert.That(barks.CurrentText, Is.EqualTo("Ладно. Посмотрим, что дальше."));
        yield return CoreTestSupport.Await(() => label.maxVisibleCharacters >= label.textInfo.characterCount);
        yield return null;
        ScreenCapture.CaptureScreenshot(Output + "/event.png");
        yield return new WaitForSecondsRealtime(.15f); // Capture is asynchronous; keep this frame unobstructed.
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        panels.OpenSettings();
        yield return null;
        Assert.That(barks.IsSpeaking, Is.False);
        Assert.That(group.alpha, Is.Zero);
        Assert.That(barks.TryPlayEvent("return_from_run"), Is.False);
        ScreenCapture.CaptureScreenshot(Output + "/menu.png");
        yield return new WaitForSecondsRealtime(.15f);
        panels.CloseAll(false);
        yield return null;
        Assert.That(barks.IsSpeaking, Is.False, "No stale speech on closing a menu.");
        Assert.That(barks.TryPlayEvent("story_reflection"), Is.False, "No immediate repeat even after interruption.");
        Assert.That(barks.TrySpeak("Тихо. Кто-то здесь есть.", trigger.transform), Is.True, "Future NPC API.");
        File.WriteAllText(Output + "/smoke.txt", "PASS: physical room/event; 95 words/min slow typewriter and complete-sentence hold; pixel font; head clearance; menu suppression; priority/repeat guards; NPC API; movement enabled.\n");
    }

    private static void Set(BunkerAmbientBarks owner, string field, object value) =>
        typeof(BunkerAmbientBarks).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(owner, value);
    private static T Read<T>(BunkerAmbientBarks owner, string field) =>
        (T)typeof(BunkerAmbientBarks).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(owner);

    private static Vector2 FindOpenSpot(BoxCollider2D zone, Transform player)
    {
        // Room centres can be occupied by the artist-authored tables/sofas.
        Bounds bounds = zone.bounds;
        for (float y = bounds.min.y + 2f; y < bounds.max.y - 2f; y += 2f)
            for (float x = bounds.min.x + 2f; x < bounds.max.x - 2f; x += 2f)
            {
                var point = new Vector2(x, y);
                if (Physics2D.OverlapBoxAll(point, new Vector2(3f, 2f), 0f)
                    .All(c => c.isTrigger || c.transform.IsChildOf(player))) return point;
            }
        Assert.Fail("No clear walking area inside the production room trigger.");
        return bounds.center;
    }

    private sealed class Results : IErrorCallbacks
    {
        public void RunStarted(ITestAdaptor tests) { }
        public void TestStarted(ITestAdaptor test) { }
        public void TestFinished(ITestResultAdaptor result) { }
        public void RunFinished(ITestResultAdaptor result)
        {
            if (!SessionState.GetBool(Running, false)) return;
            SessionState.EraseBool(Running);
            SessionState.EraseBool(AnyRun);
            Directory.CreateDirectory(Output);
            TestRunnerApi.SaveResultToFile(result, Output + "/results.xml");
        }
        public void OnError(string message)
        {
            if (!SessionState.GetBool(Running, false)) return;
            SessionState.EraseBool(Running);
            SessionState.EraseBool(AnyRun);
            Directory.CreateDirectory(Output);
            File.WriteAllText(Output + "/error.txt", message);
        }
    }
}
#endif
