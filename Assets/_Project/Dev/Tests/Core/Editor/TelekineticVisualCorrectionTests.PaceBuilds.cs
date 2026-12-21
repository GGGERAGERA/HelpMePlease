#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEngine;
using UnityEngine.TestTools;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;

// Examples from §4.5. Select reproducible seeds, not bespoke hands. All parts require real pickup XP.
public sealed partial class TelekineticVisualCorrectionTests
{
    [UnityTest, Timeout(180000)] public IEnumerator GrinderBuild() => Example(4564,
        (Part.Saw,-2,-1), (Part.Slow,-1,1), (Part.FR,-1,-2), (Part.Saw,1,-1), (Part.Knock,1,-2));

    [UnityTest, Timeout(180000)] public IEnumerator BatteryBuild() => Example(1078,
        (Part.Sniper,1,0), (Part.Sniper,-1,0), (Part.Pierce,2,0), (Part.Echo,-2,-2));

    [UnityTest, Timeout(180000)] public IEnumerator RicochetBuild() => Example(320,
        (Part.Shotgun,1,0), (Part.Pistol,-1,0), (Part.RIC,-2,-1), (Part.FR,0,-2));

    [UnityTest, Timeout(180000)] public IEnumerator CrossfireBuild() => Example(569,
        (Part.Sniper,1,0), (Part.DMG,2,0), (Part.Link,1,-1));

    [UnityTest, Timeout(180000)] public IEnumerator TimeTrapBuild() => Example(459,
        (Part.Slow,0,-2), (Part.Pierce,-1,-1), (Part.Echo,1,-1));

    [UnityTest, Timeout(180000)] public IEnumerator HunterBuild() => Example(98,
        (Part.Shotgun,1,0), (Part.FR,1,-1));

    [UnityTest, Timeout(360000)]
    public IEnumerator LightningBuild() => PaceRun(false, true, 7528, new[] {
        (Part.Shotgun,1,0), (Part.Chain,1,-2), (Part.Splash,2,0)
    }, AnomalyPowerType.GravityOrb);

    [UnityTest, Timeout(360000)]
    public IEnumerator FortressBuild() => PaceRun(false, true, 528, new[] {
        (Part.Shotgun,1,0), (Part.Knock,1,-1), (Part.Saw,-2,-1)
    }, AnomalyPowerType.RedBeam);

    private static IEnumerator Example(int seed, params (Part kind,int x,int y)[] parts) =>
        PaceRun(false, true, seed, parts);

    private sealed partial class PaceTrial
    {
        readonly (Part kind,int x,int y)[] plan;
        int mounted;
        public AnomalyPowerType? Power;
        ProductionAnomalySite special;
        WorldEvent SiteEvent => (WorldEvent)typeof(ProductionAnomalySite).GetField("activeEvent", Hidden).GetValue(special);
        bool ExampleReady => PiecesReady && (!Power.HasValue || run.AnomalyInventory.CurrentItem?.PowerType == Power);
        void CheckSite()
        {
            special = ProductionAnomalySite.ActiveSites.Single(s=>s.IsSpecial);
            Log($"site={special.SpecialPower} event={SiteEvent?.GetType().Name}");
            Assert.That(special.SpecialPower, Is.EqualTo(Power));
            Assert.That(SiteEvent is OrbitalRelayEvent || SiteEvent is CorridorEvent);
        }
        bool PiecesReady => plan != null && mounted == plan.Length;

        int PickExample(OrbitalRewardData[] hand)
        {
            var wanted = plan[mounted].kind;
            int index = System.Array.FindIndex(hand, c => OrbitalRewardProvider.GetRigPart(c.RewardKind) == wanted);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"Missing {wanted} in {string.Join(",",hand.Select(c=>c.RewardKind))}");
            Log($"offer t={elapsed:F1} [{string.Join(",",hand.Select(c=>c.RewardKind))}] pick={wanted}");
            return index;
        }

        void MountExample()
        {
            var (part, x, y) = plan[mounted];
            Assert.That(rig.Build.Reserve.Single().Kind, Is.EqualTo(part));
            Assert.That(rig.Place(part, new Vector2Int(x,y), part == Part.Link ? 1 : 0), Is.True,
                $"Could not install {part} at ({x},{y}) in {string.Join(",",rig.Build.Items.Select(w=>w.Kind.ToString()+w.Position))}");
            mounted++;
            if (PiecesReady && plan.Length == 2)
                Assert.That(rig.Move(rig.Build.Items.Single(w=>w.Kind == Part.Shotgun),new Vector2Int(2,-1)));
        }

        void CheckExample()
        {
            var build = rig.Build;
            Assert.That(ExampleReady);
            if (Power.HasValue) Assert.That(special.CompletedMainEvents, Is.EqualTo(2));
            Assert.That(build.ValidateInventory());
            Assert.That(build.Items.Count, Is.GreaterThanOrEqualTo(1+plan.Length));
            foreach (var module in build.Items.Where(w=>w.IsModule))
                Assert.That(rig.LinkedWeapons(module), Is.GreaterThanOrEqualTo(module.Kind==Part.Link?2:1), module.Kind.ToString());
            Log($"confirmed t={elapsed:F1} xp={xp} hp={hp.CurrentHealth} " +
                string.Join(",",build.Items.Select(w=>$"{w.Kind}@{w.Position}")));
        }
    }
}
#endif
