#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;
using Card = Subject42.Combat.OrbitalStation.OrbitalRewardKind;

public sealed partial class TelekineticVisualCorrectionTests
{
    [Category("Core"), UnityTest, Timeout(180000)]
    public IEnumerator RewardProgressionInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckProgression);
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator CasinoExpansionInMvp()
    {
        OpenStartScreen();
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", 6); // Saved ring from a previous game version.
        yield return new EnterPlayMode();
        yield return SelectVika();
        yield return StartExpedition();
        yield return CheckCasinoExpansion();
    }

    private static IEnumerator CheckCasinoExpansion()
    {
        for (int sector = 1; sector <= 5; sector++)
        {
            var run = RunStateManager.Instance;
            Assert.That(run.CurrentLevel, Is.EqualTo(sector));
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None));
            var build = run.OrbitalStationState.Telekinetic;
            Assert.That(build.AvailableRadius, Is.EqualTo(3), "Only the pending ring can expand the starting grid.");
            var manager = UpgradeManager.Instance;
            manager.ShowLevelUpChoices(sector + 1);
            var choices = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
            Assert.That(choices.Length, Is.EqualTo(3));
            Assert.That(choices.Any(c => c.RewardKind == Card.RigExpansion), Is.EqualTo(sector == 5));
            yield return ClickReward(sector == 5 ? 2 : 0);
            if (sector == 5) Assert.That(build.AvailableRadius, Is.EqualTo(4));
            else yield return NextSector();
        }
    }

    private static IEnumerator NextSector()
    {
        var run = RunStateManager.Instance;
        int previous = run.CurrentLevel;
        var build = run.OrbitalStationState.Telekinetic;
        var owned = build.Items.Concat(build.Reserve).ToArray();
        bool weapon = run.CurrentSector.RouteNode.RewardProfile == RewardProfile.WeaponLevel;
        var target = owned.Where(item => (weapon ? item.IsWeapon : item.CanMerge) && item.Level < 3)
            .OrderBy(item => item.Level).FirstOrDefault();
        var levels = owned.ToDictionary(item => item.Id, item => item.Level);
        int radius = build.AvailableRadius;
        yield return CoreTestSupport.LeaveSectorViaExit();
        var choice = Object.FindFirstObjectByType<LevelChoiceManager>();
        yield return CoreTestSupport.Await(() => choice.IsChoosing);
        Assert.That(choice.DebugSelectFirstRule(), Is.True);
        yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning &&
            run.CurrentLevel == previous + 1 && RunFlowController.Instance.Phase == RunPhase.NormalSector);
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        build = run.OrbitalStationState.Telekinetic;
        Assert.That(build.AvailableRadius, Is.EqualTo(radius));
        var after = build.Items.Concat(build.Reserve).ToList();
        Assert.That(after.Count, Is.EqualTo(owned.Length + (target == null ? 1 : 0)));
        foreach (var item in owned)
            Assert.That(after.Single(p => p.Id == item.Id).Level, Is.EqualTo(levels[item.Id] + (target == item ? 1 : 0)));
        if (target == null)
        {
            var bonus = build.Reserve.Single(item => !levels.ContainsKey(item.Id));
            Assert.That(bonus.Kind, Is.EqualTo(weapon ? Part.Pistol : Part.DMG));
            Assert.That(bonus.Level, Is.EqualTo(2));
        }
    }

    private static IEnumerator ClickReward(int index)
    {
        var manager = UpgradeManager.Instance;
        var expected = manager.DebugCurrentChoices[index];
        var panel = Object.FindFirstObjectByType<UpgradePanelView>();
        var button = panel.CardViews[index].GetComponent<Button>();
        yield return CoreTestSupport.Await(button.IsInteractable);
        Assert.That(button.GetComponentsInChildren<TMP_Text>().Any(label =>
            label.GetParsedText() == LocalizationService.Instance.Get(expected.upgradeName)), Is.True);
        button.onClick.Invoke();
        yield return RewardScenarioAssertions.FinishReward();
    }

    private static IEnumerator CheckProgression(CharacterSpawner player)
    {
        int level = 1;
        for (int sector = 1; sector <= 5; sector++)
        {
            var run = RunStateManager.Instance;
            var manager = UpgradeManager.Instance;
            var build = run.OrbitalStationState.Telekinetic;
            Assert.That(run.CurrentLevel, Is.EqualTo(sector));
            Assert.That(build.AvailableRadius, Is.EqualTo(sector <= 3 ? 2 : 3));
            Assert.That(run.AnomalyInventory.IsEmpty, Is.True, "Passing a site must not grant an ability.");
            Assert.That(manager.GetEligibleNormalRewards().Cast<OrbitalRewardData>()
                .Any(card => card.RewardKind == Card.RigExpansion), Is.False, "No automatic expansion in a reel.");
            if (sector == 3)
            {
                yield return Subject42RewardProgressionTests.CheckChest();
                Assert.That(build.AvailableRadius, Is.EqualTo(2));
            }
            int commits = 0;
            manager.RewardCommitted += _ => commits++;
            int hands = sector == 3 || sector == 5 ? 2 : 1;
            for (int i = 0; i < hands; i++)
            {
                bool offered = sector == 3 || sector == 5 && i == 0;
                bool take = offered && (sector == 5 || i == 1);
                int before = build.AvailableRadius;
                manager.ShowLevelUpChoices(++level);
                var choices = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
                Assert.That(choices.Length, Is.EqualTo(3));
                Assert.That(choices.Select(c => c.RewardKind).Distinct().Count(), Is.EqualTo(3));
                Assert.That(OrbitalRewardProvider.GetModuleKind(choices[0].RewardKind).HasValue);
                if (sector == 1) Assert.That(choices[0].RewardKind, Is.Not.EqualTo(Card.Pistol));
                Assert.That(OrbitalRewardProvider.GetRigPart(choices[1].RewardKind).HasValue);
                Assert.That(OrbitalRewardProvider.GetModuleKind(choices[1].RewardKind), Is.Null);
                Assert.That(choices[2].RewardKind == Card.RigExpansion, Is.EqualTo(offered));
                if (i == 0 && sector is 1 or 3 or 5)
                {
                    yield return new WaitForSecondsRealtime(.45f);
                    yield return Capture("offers-" + sector);
                }
                yield return ClickReward(take ? 2 : sector == 1 ? 0 : 1);
                Assert.That(commits, Is.EqualTo(i + 1));
                Assert.That(build.AvailableRadius, Is.EqualTo(before + (take ? 1 : 0)));
                Assert.That(build.ValidateInventory(), Is.True);
            }
            if (sector < 5) yield return NextSector();
        }
    }
}
#endif
