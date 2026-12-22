#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class Workshop42Tests
{
    private const string ScenePath = "Assets/_Project/Dev/Labs/Workshop42/Workshop42.unity";
    private const string StartSceneKey = "Workshop42Tests.StartScene";
    private const string Output = "Artifacts/GeneratedQA/Workshop42/Walk";

    [UnityTearDown]
    public IEnumerator RestoreEditor()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        string previous = SessionState.GetString(StartSceneKey, "unset");
        if (previous == "unset") yield break;
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous)
            ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
        SessionState.EraseString(StartSceneKey);
    }

    [UnityTest, Timeout(90000)]
    public IEnumerator WalkFromCatToCryopodAndBack()
    {
        SessionState.SetString(StartSceneKey, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        BunkerDebugTools.SetGameView1600();
        yield return new EnterPlayMode();
        yield return WalkRooms();
    }

    private static IEnumerator WalkRooms()
    {
        Assert.That(Camera.main.gameObject.scene.path, Is.EqualTo(ScenePath));
        var movement = GameObject.FindWithTag("Player").GetComponent<CharacterMovement2D>();
        var body = movement.GetComponent<Rigidbody2D>();
        var feet = movement.GetComponent<CircleCollider2D>();
        var art = movement.VisualRoot.GetComponent<SpriteRenderer>();
        var cat = GameObject.Find("DozingCat").GetComponent<SpriteRenderer>();
        var heart = GameObject.Find("Affection").GetComponent<SpriteRenderer>();
        var pod = GameObject.Find("BreachedTank").GetComponent<BoxCollider2D>();
        var glass = GameObject.Find("Suspension").GetComponent<SpriteRenderer>();
        var table = GameObject.Find("TeaTable").GetComponent<BoxCollider2D>();
        var gate = GameObject.Find("Airlock").GetComponent<SpriteRenderer>();
        Vector2 direction = Vector2.zero;
        float priorStep = Time.captureDeltaTime;
        movement.MovementIntent = () => direction;
        Directory.CreateDirectory(Output);
        try
        {
            Time.captureFramerate = 60;
            yield return PauseFor(.4f);
            Assert.That(art.isVisible && cat.isVisible && glass.isVisible, Is.True);
            Assert.That(heart.enabled, Is.False);
            var resting = glass.sprite;
            Assert.That(resting, Is.Not.Null);
            Vector2 start = body.position;
            ScreenCapture.CaptureScreenshot(Output + "/start.png");

            // Approach the sofa from below. The table must stop the player, but not the greeting.
            direction = Vector2.left;
            yield return CoreTestSupport.Await(() => body.position.x <= table.bounds.center.x + .22f);
            Assert.That(movement.GetComponentInChildren<Animator>().GetFloat("Speed"), Is.GreaterThan(.5f));
            direction = Vector2.up;
            yield return PauseFor(.45f);
            Assert.That(feet.IsTouching(table), Is.True);
            direction = Vector2.zero;
            yield return PauseFor(.48f);
            Assert.That(heart.enabled, Is.True);
            Assert.That(glass.sprite, Is.Not.Null.And.Not.SameAs(resting));
            ScreenCapture.CaptureScreenshot(Output + "/greeting.png");
            yield return PauseFor(.6f);

            direction = Vector2.down;
            yield return CoreTestSupport.Await(() => body.position.y <= gate.transform.position.y);
            direction = Vector2.right;
            yield return CoreTestSupport.Await(() => body.position.x >= gate.transform.position.x);
            Assert.That(art.transform.localScale.x, Is.Negative);
            Assert.That(gate.color.a, Is.GreaterThan(.5f));
            Assert.That(heart.enabled, Is.False);
            ScreenCapture.CaptureScreenshot(Output + "/passage.png");

            yield return CoreTestSupport.Await(() => body.position.x >= pod.bounds.center.x - .2f);
            direction = Vector2.up;
            yield return PauseFor(.55f);
            Assert.That(feet.IsTouching(pod), Is.True);
            direction = Vector2.zero;
            yield return PauseFor(.25f);
            ScreenCapture.CaptureScreenshot(Output + "/cryo.png");
            yield return PauseFor(.4f);

            direction = Vector2.down;
            yield return CoreTestSupport.Await(() => body.position.y <= gate.transform.position.y);
            direction = Vector2.left;
            yield return CoreTestSupport.Await(() => body.position.x <= start.x + .18f);
            direction = Vector2.zero;
            yield return PauseFor(.4f);
            Assert.That(art.transform.localScale.x, Is.Positive);
            Assert.That(Vector2.Distance(body.position, start), Is.LessThan(.45f));

            // Cross from one side of the door frame to the other in one dash.
            direction = Vector2.right;
            yield return CoreTestSupport.Await(() => body.position.x >= gate.transform.position.x - 1.6f);
            Assert.That(movement.DashKey, Is.EqualTo(KeyCode.Space));
            typeof(CharacterMovement2D).GetMethod("TryStartDash", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(movement, null);
            direction = Vector2.zero;
            yield return PauseFor(.3f);
            Assert.That(movement.DashCooldownRemaining, Is.Positive);
            Assert.That(body.position.x, Is.GreaterThan(gate.transform.position.x + 1f));
            ScreenCapture.CaptureScreenshot(Output + "/after-dash.png");
            yield return PauseFor(.1f);
        }
        finally
        {
            Time.captureDeltaTime = priorStep;
            movement.MovementIntent = null;
        }
    }

    // The editor test runner advances nested enumerators, not player yield instructions.
    private static IEnumerator PauseFor(float seconds)
    {
        float until = Time.time + seconds;
        while (Time.time < until) yield return null;
    }
}
#endif
