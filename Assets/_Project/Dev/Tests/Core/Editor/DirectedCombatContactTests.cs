#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class DirectedCombatContactTests
{
    [SetUp] public void Preserve() => CoreTestSupport.PreservePreferences();

    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
    }

    [TestCase("Dark")]
    [TestCase("Blue")]
    [TestCase("White")]
    [TestCase("BigGait")]
    public void SpiderHurtVolumeFitsWideSprite(string variant)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            $"Assets/_Project/prefabs/Enemies/p_Enemy_Spider{variant}.prefab");
        Assert.That(prefab, Is.Not.Null);
        var hurt = prefab.GetComponent<CapsuleCollider2D>();
        var physical = prefab.GetComponent<CircleCollider2D>();
        Assert.That(hurt.isTrigger, Is.True);
        Assert.That(hurt.direction, Is.EqualTo(CapsuleDirection2D.Horizontal));
        Assert.That(hurt.size.x, Is.GreaterThanOrEqualTo(1f));
        Assert.That(Mathf.Abs(hurt.offset.y), Is.LessThan(.05f));
        Assert.That(physical.radius, Is.EqualTo(.25f));
        Assert.That(physical.isTrigger, Is.False);
    }

    [UnityTest, Timeout(30000)]
    public IEnumerator DirectedShotHitsCrateOnceAndHeroContactOpensLoot()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return VerifyDirectedContactInPlayMode();
    }

    // Start the closure-bearing iterator after the EditMode-to-PlayMode domain reload.
    private static IEnumerator VerifyDirectedContactInPlayMode()
    {
        var config = AssetDatabase.LoadAssetAtPath<OrbitalPresentationConfig>(
            "Assets/_Project/Data/Orbital/OrbitalPresentationConfig.asset");
        OrbitalPresentationConfig.Configure(config);
        var runtime = new GameObject("Combat contact test");
        var combat = new ProductionOrbitalCombatAdapter(runtime.transform, null);
        var crateObject = new GameObject("Crate");
        crateObject.transform.position = new Vector3(2f, 0f);
        crateObject.AddComponent<BoxCollider2D>().isTrigger = true;
        crateObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var crate = crateObject.AddComponent<WorldBreakable>();
        var settings = OrbitalWeaponSettings.Pistol();
        settings.BodyPierces = 2;
        settings.Presentation = config.PistolProjectile;
        int brokenCount = 0;
        void CountBreak(WorldBreakable item) { if (item == crate) brokenCount++; }
        WorldBreakable.Broken += CountBreak;
        try
        {
            combat.SpawnRigDirectionalProjectile(Vector2.zero, Vector2.right, settings, null, 20f, 1, 0);
            combat.Tick(.25f);
            Assert.That(crate.IsBroken, Is.False, "Two colliders on one crate must count as one damage contact.");
            combat.SpawnRigDirectionalProjectile(Vector2.zero, Vector2.right, settings, null, 20f, 1, 0);
            combat.Tick(.25f);
            Assert.That(crate.IsBroken, Is.True, "Two directed shots must break a 40 HP crate.");
            Assert.That(brokenCount, Is.EqualTo(1));

            var bodyCrate = new GameObject("Body-contact crate");
            bodyCrate.transform.position = Vector3.right * 10f;
            bodyCrate.AddComponent<BoxCollider2D>().isTrigger = true;
            var contactBreakable = bodyCrate.AddComponent<WorldBreakable>();
            var chestObject = new GameObject("Contact chest");
            chestObject.transform.position = Vector3.right * 13f;
            chestObject.AddComponent<CircleCollider2D>().isTrigger = true;
            var chest = chestObject.AddComponent<WorldLootChest>();
            var player = new GameObject("Living hero");
            player.transform.position = Vector3.right * 8f;
            var health = player.AddComponent<PlayerHealth>();
            health.currentHealth = 100f;
            player.AddComponent<CircleCollider2D>().radius = .25f;
            var body = player.AddComponent<Rigidbody2D>();
            body.gravityScale = 0;
            yield return null;
            body.position = Vector2.right * 10f;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(contactBreakable.IsBroken, Is.True, "Walking into a crate still breaks it.");
            body.position = Vector2.right * 13f;
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(chest.State, Is.EqualTo(WorldLootChest.ChestState.Opening));
            Assert.That(WorldLootRewardReel.IsActive, Is.True, "Opening uses the original reward reservation.");
            Assert.That(chest.HasInteractionPrompt, Is.False);
            chest.Interact();
            Assert.That(chest.State, Is.EqualTo(WorldLootChest.ChestState.Opening));
            chestObject.SetActive(false);
            Assert.That(WorldLootRewardReel.IsActive, Is.False, "Disabling an opening chest releases its one reservation.");
            Object.Destroy(player); Object.Destroy(chestObject); Object.Destroy(bodyCrate);
        }
        finally
        {
            WorldBreakable.Broken -= CountBreak;
            combat.Teardown();
            Object.Destroy(runtime); Object.Destroy(crateObject);
        }
    }
}
#endif