#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

// A production run provides the real flow, player, spawn profile and encounter coordinator.
// Move only the sector clock/route snapshot, so this test does not wait for several live sectors.
public sealed class FirstSectorAssaultPacingTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [SetUp] public void Preserve()
    {
        PlayerPrefs.BeginSandbox(true);
        CoreTestSupport.PreservePreferences();
    }

    [UnitySetUp] public IEnumerator BeginRun() => CoreTestSupport.BeginRun();

    [UnityTearDown] public IEnumerator Cleanup()
    {
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
        PlayerPrefs.EndSandbox();
    }

    [UnityTest, Timeout(60000)]
    public IEnumerator OnlyFirstAutomaticAssaultOnEasyD1UsesFourSecondBreath()
    {
        var spawner = Object.FindFirstObjectByType<EnemySpawner>();
        var flow = RunFlowController.Instance;
        var run = RunStateManager.Instance;
        yield return CoreTestSupport.Await(() => spawner.CanStartAssault);
        var stage = AssetDatabase.LoadAssetAtPath<StageProfileData>(
            "Assets/_Project/Data/Stages/StageProfiles/StageProfile_01.asset");
        var d1 = AssetDatabase.LoadAssetAtPath<SurfaceSectorDefinition>("Assets/_Project/Data/SurfaceMap/Sector_D1.asset");
        var a1 = AssetDatabase.LoadAssetAtPath<SurfaceSectorDefinition>("Assets/_Project/Data/SurfaceMap/Sector_A1.asset");
        var d2 = AssetDatabase.LoadAssetAtPath<SurfaceSectorDefinition>("Assets/_Project/Data/SurfaceMap/Sector_D2.asset");
        Assert.That(d1.Id, Is.EqualTo("D1")); Assert.That(a1.Id, Is.EqualTo("A1")); Assert.That(d2.Id, Is.EqualTo("D2"));
        Assert.That(Read<float>(spawner,"assaultBreathDuration"), Is.EqualTo(8f), "Keep the authored global breath duration.");

        for (int sector = 2; sector <= 4; sector++)
        {
            Configure(spawner, flow, run, stage, null, sector, RouteDifficulty.Easy);
            AssertEightSecondAutomaticBreath(spawner, flow, "mid-route formation");
            var type = Read<AssaultEventType?>(spawner, "pendingAssault");
            Assert.That(type.HasValue, Is.True);
            Assert.That(sector switch
            {
                2 => type is AssaultEventType.Stampede or AssaultEventType.Encirclement,
                3 => type == AssaultEventType.ShooterSquad,
                _ => type is AssaultEventType.Crossfire or AssaultEventType.BomberRush
            }, Is.True, $"Sector {sector}: {type}");
        }
        // Controls run before the RED target, proving eight seconds remain elsewhere.
        Configure(spawner, flow, run, stage, d1, RunRoute.FirstSector, RouteDifficulty.Medium);
        AssertEightSecondAutomaticBreath(spawner,flow,"D1 at medium difficulty");
        Configure(spawner, flow, run, stage, d1, RunRoute.FirstSector, RouteDifficulty.Hard);
        AssertEightSecondAutomaticBreath(spawner,flow,"D1 at hard difficulty");
        Configure(spawner, flow, run, stage, a1, RunRoute.FirstSector, RouteDifficulty.Easy);
        AssertEightSecondAutomaticBreath(spawner,flow,"another authored location at easy difficulty");
        Configure(spawner, flow, run, stage, d2, 2, RouteDifficulty.Easy);
        AssertEightSecondAutomaticBreath(spawner,flow,"later easy sector");
        Configure(spawner, flow, run, stage, null, 2, RouteDifficulty.Easy);
        AssertEightSecondAutomaticBreath(spawner,flow,"later generated route with no expedition reference");

        Configure(spawner, flow, run, stage, d1, RunRoute.FirstSector, RouteDifficulty.Easy);
        // Requests from world sites must preserve their original eight-second admission window.
        var manual = spawner.RequestRandomSiteAssault(_ => { });
        Assert.That(manual.Status, Is.EqualTo(AssaultRequestStatus.Accepted));
        Assert.That(Read<float>(spawner,"breathRemaining"), Is.EqualTo(8f));
        spawner.CancelAssaultRequest(manual.RequestId);

        // Even a hypothetical subsequent automatic assault on the same initial route must not use the exception.
        var progress = typeof(EnemySpawner).GetField("firstAutomaticAssault", Hidden);
        progress.SetValue(spawner, System.Enum.Parse(progress.FieldType,"Complete"));
        AssertEightSecondAutomaticBreath(spawner,flow,"subsequent automatic assault on D1");

        Configure(spawner, flow, run, stage, d1, RunRoute.FirstSector, RouteDifficulty.Easy);
        float scheduled = Read<float>(spawner,"assaultNextAt");
        Assert.That(scheduled, Is.InRange(15f,20f), "The formation remains scheduled 10–15 seconds before the exit.");
        TickAt(spawner, flow, scheduled-6f);
        Assert.That(spawner.IsAssaultBreathing, Is.False,
            "RED: the first easy D1 automatic formation still has six seconds remaining, so ordinary spawning must not be suspended yet.");
        Assert.That(spawner.NormalRefillMultiplier, Is.EqualTo(1f));
        TickAt(spawner, flow, scheduled-3.99f);
        Assert.That(spawner.IsAssaultBreathing, Is.True);
        Assert.That(spawner.NormalRefillMultiplier, Is.Zero);
        Assert.That(Read<float>(spawner,"breathRemaining"), Is.EqualTo(4f), "Only the pending first automatic D1 breath is shortened.");
        Assert.That(Read<float>(spawner,"assaultNextAt"), Is.EqualTo(scheduled), "Keep formation timing unchanged, not move it earlier.");
    }

    static void Configure(EnemySpawner spawner, RunFlowController flow, RunStateManager run,
        StageProfileData stage, SurfaceSectorDefinition expedition, int sector, RouteDifficulty difficulty)
    {
        var node = (RouteNode)System.Activator.CreateInstance(typeof(RouteNode), Hidden, null,
            new object[] {sector, 0, 3, null, RewardProfile.WeaponLevel, difficulty, expedition}, null);
        // The metadata (authored ID, actual sector number and difficulty) is the same as a real route node.
        run.SetCurrentSector(new RunSector(sector,stage,node.WorldRule,run.CurrentSector.LocalAnomaly,node));
        spawner.StopSpawning();
        flow.InitializeSector(stage);
        spawner.SetSpawnProfile(stage.SpawnProfile,sector);
        spawner.ResumeSpawning();
        Assert.That(spawner.CanStartAssault,Is.True);
        Assert.That(spawner.IsAssaultBreathing,Is.False);
    }

    static void AssertEightSecondAutomaticBreath(EnemySpawner spawner, RunFlowController flow, string scenario)
    {
        float scheduled = Read<float>(spawner,"assaultNextAt");
        TickAt(spawner,flow,scheduled-8.01f);
        Assert.That(spawner.IsAssaultBreathing,Is.False,scenario);
        TickAt(spawner,flow,scheduled-7.99f);
        Assert.That(spawner.IsAssaultBreathing,Is.True,scenario);
        Assert.That(Read<float>(spawner,"breathRemaining"),Is.EqualTo(8f),scenario);
        Assert.That(spawner.NormalRefillMultiplier,Is.Zero,scenario);
    }

    static T Read<T>(EnemySpawner spawner, string field) => (T)typeof(EnemySpawner).GetField(field,Hidden).GetValue(spawner);
    static void TickAt(EnemySpawner spawner, RunFlowController flow, float elapsed)
    {
        typeof(RunFlowController).GetProperty(nameof(RunFlowController.SectorElapsedTime)).SetValue(flow,elapsed);
        typeof(EnemySpawner).GetMethod("UpdateAssaultEvents",Hidden).Invoke(spawner,null);
    }
}
#endif