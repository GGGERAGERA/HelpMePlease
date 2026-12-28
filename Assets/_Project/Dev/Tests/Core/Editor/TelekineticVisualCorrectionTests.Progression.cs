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
        PlayerPrefs.SetInt("TOTAL_GOLD", 20);
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return SelectVika();
        var wallet = CurrencyManager.Instance;
        Assert.That(wallet.TotalGold, Is.EqualTo(20));
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        panels.OpenOrbitalSlot();
        yield return null;
        Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None), "Old expansion must be redeemed at the real slot window.");
        Assert.That(wallet.TotalGold, Is.EqualTo(70));
        Assert.That(OrbitalSlotMachine.CanSpin(wallet), Is.True);
        panels.CloseAll(false);
        panels.OpenOrbitalSlot();
        yield return null;
        Assert.That(wallet.TotalGold, Is.EqualTo(70), "Reopening must not pay twice.");
        panels.CloseAll(false);
        // A separate historic receipt must also redeem on run startup without opening the slot.
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", 6);
        yield return StartExpedition();
        Assert.That(wallet.TotalGold, Is.EqualTo(120));
        yield return CheckCasinoExpansion();
    }

    private static IEnumerator CheckCasinoExpansion()
    {
        for (int sector = 1; sector <= 5; sector++)
        {
            var run = RunStateManager.Instance;
            Assert.That(run.CurrentLevel, Is.EqualTo(sector));
            Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.None), "The compensated receipt cannot be granted again.");
            var build = run.OrbitalStationState.Telekinetic;
            Assert.That(build.PermanentField, Is.EqualTo(PermanentGridProgression.DefaultMask));
            var manager = UpgradeManager.Instance;
            manager.ShowLevelUpChoices(sector + 1);
            var choices = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
            Assert.That(choices.Length, Is.EqualTo(3));
            Assert.That(choices.Any(c => c.RewardKind == Card.RigExpansion), Is.False);
            yield return ClickReward(0);
            Assert.That(build.PermanentField, Is.EqualTo(PermanentGridProgression.DefaultMask));
            if (sector < 5) yield return NextSector();
        }
    }

    private static IEnumerator NextSector()
    {
        var run = RunStateManager.Instance;
        int previous = run.CurrentLevel;
        var build = run.OrbitalStationState.Telekinetic;
        var mask = build.PermanentField;
        bool weapon = run.CurrentSector.RouteNode.RewardProfile == RewardProfile.WeaponLevel;
        var levels = build.Items.Concat(build.Reserve).ToDictionary(item => item.Id, item => item.Level);
        yield return CoreTestSupport.LeaveSectorViaExit(false);
        var manager = UpgradeManager.Instance;
        var cards = manager.DebugCurrentChoices.OfType<OrbitalRewardData>().ToArray();
        Assert.That(cards, Has.Length.EqualTo(manager.DebugCurrentChoices.Count), "Route should offer new parts, not ranks.");
        Assert.That(cards, Is.Not.Empty);
        Assert.That(cards.All(card => OrbitalRewardProvider.GetModuleKind(card.RewardKind) is not OrbitalModuleKind kind ||
            OrbitalRewardProvider.IsModuleUnlocked(kind)), Is.True, "Sector rewards cannot contain locked weapons.");
        var promised = OrbitalRewardProvider.GetRigPart(cards[0].RewardKind).Value;
        Assert.That(TelekineticRig.WeaponKind(promised), Is.EqualTo(weapon));
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.True);
        Assert.That(manager.DebugSelectCurrentChoice(0), Is.False, "A second click must not grant again.");
        Assert.That(Object.FindFirstObjectByType<OrbitalStationRuntime>().InputOwner.IsConstructing, Is.False);
        var choice = Object.FindFirstObjectByType<LevelChoiceManager>();
        yield return CoreTestSupport.Await(() => choice.IsChoosing);
        Assert.That(choice.DebugSelectFirstRule(), Is.True);
        yield return CoreTestSupport.Await(() => !SceneTransitionOverlay.IsTransitioning &&
            run.CurrentLevel == previous + 1 && RunFlowController.Instance.Phase == RunPhase.NormalSector);
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
        build = run.OrbitalStationState.Telekinetic;
        Assert.That(build.PermanentField, Is.EqualTo(mask));
        AssertNewPart(build, levels, promised);
    }

    private static void AssertNewPart(TelekineticBuild build, System.Collections.Generic.Dictionary<int, int> levels, Part promised)
    {
        var after = build.Items.Concat(build.Reserve).ToList();
        Assert.That(after.Count, Is.EqualTo(levels.Count + 1));
        foreach (var old in levels)
            Assert.That(after.Single(p => p.Id == old.Key).Level, Is.EqualTo(old.Value));
        var bonus = build.Reserve.Single(item => !levels.ContainsKey(item.Id));
        Assert.That(bonus.Kind, Is.EqualTo(promised));
        Assert.That(bonus.Level, Is.EqualTo(1));
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator DirectedRunRewardsInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return SelectVika();
        yield return StartExpedition();
        yield return NextSector();
        var run = RunStateManager.Instance;
        var build = run.OrbitalStationState.Telekinetic;
        var mask = build.PermanentField;
        var levels = build.Items.Concat(build.Reserve).ToDictionary(item => item.Id, item => item.Level);
        var manager = UpgradeManager.Instance;
        manager.ShowLevelUpChoices(2);
        var choice = manager.DebugCurrentChoices.Cast<OrbitalRewardData>()
            .Select((card, index) => (card, index))
            .First(entry => OrbitalRewardProvider.GetRigPart(entry.card.RewardKind).HasValue);
        var promised = OrbitalRewardProvider.GetRigPart(choice.card.RewardKind).Value;
        Assert.That(manager.DebugSelectCurrentChoice(choice.index), Is.True);
        Assert.That(manager.DebugSelectCurrentChoice(choice.index), Is.False);
        Assert.That(manager.IsRewardQueueIdle, Is.True, "XP grant must not force construction.");
        Assert.That(build.PermanentField, Is.EqualTo(mask));
        AssertNewPart(build, levels, promised);
        yield return Subject42RewardProgressionTests.CheckChest();
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        Assert.That(station.InputOwner.IsConstructing, Is.False);
        var rig = station.Rig;
        // Test independent FR stacks outside local fields. A weapon crossing into Berserk during
        // a placement changes its field multiplier, which is intentionally a separate test.
        var bounds = GameplayAreaService.Instance.PlayableArea.bounds;
        Vector2? neutral = null;
        for (int y = 2; y < 18 && !neutral.HasValue; y++)
            for (int x = 2; x < 18 && !neutral.HasValue; x++)
            {
                var point = new Vector2(Mathf.Lerp(bounds.min.x, bounds.max.x, x / 20f), Mathf.Lerp(bounds.min.y, bounds.max.y, y / 20f));
                if (Enumerable.Range(0, 9).All(i => LevelAnomalyController.Instance.FindOrbitZone(point +
                    new Vector2(i % 3 - 1, i / 3 - 1) * 3f) == null)) neutral = point;
            }
        Assert.That(neutral.HasValue, Is.True, "Fixture needs a neutral area for all weapon/module positions.");
        var body = station.Owner.Transform.GetComponent<Rigidbody2D>();
        body.position = neutral.Value;
        body.transform.position = neutral.Value;
        body.linearVelocity = Vector2.zero;
        Physics2D.SyncTransforms();
        yield return null;
        yield return null;
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        CheckConstructorHoverHints(rig);
        build.Grant(Part.FR);
        build.Grant(Part.FR);
        CheckConstructorPreviewLanguage(rig);
        var hintFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var hintPanel = typeof(TelekineticRig).GetField("panelView", hintFlags).GetValue(rig);
        string Hint() => (string)typeof(TelekineticConstructorPanel).GetProperty("MergeHint", hintFlags).GetValue(hintPanel);
        Assert.That(Hint(), Does.Contain("upgrade"));
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        Assert.That(Hint(), Does.Contain("Перетащи"));
        yield return Capture("merge-stock-hint");
        LocalizationService.Instance.SetLanguage(GameLanguage.English);
        var gun = build.Items.Single(item => item.IsWeapon);
        float baseRate = rig.RateFactor(gun);
        Assert.That(baseRate, Is.EqualTo(1f).Within(.001f));
        Assert.That(rig.Place(Part.FR, new Vector2Int(1, 1)), Is.True);
        var first = build.At(new Vector2Int(1, 1));
        var second = build.Reserve.First(item => item.Kind == Part.FR);
        float firstRate = rig.RateFactor(gun);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        void DragModule()
        {
            typeof(TelekineticRig).GetMethod("BeginHold", flags).Invoke(rig, new object[] { second, second.Position, true, Vector2.zero });
            typeof(TelekineticRig).GetMethod("FinishHold", flags).Invoke(rig, new object[] { new Vector2(100, 100), first.Position, true });
            Assert.That(typeof(TelekineticRig).GetField("mergeKeep", flags).GetValue(rig), Is.SameAs(first));
        }
        DragModule();
        yield return Capture("module-merge-confirm");
        var resolve = typeof(TelekineticRig).GetMethod("ResolveWeaponMerge", flags);
        resolve.Invoke(rig, new object[] { false });
        Assert.That(build.Reserve.Contains(second), Is.True);
        Assert.That(first.Level, Is.EqualTo(1));
        Assert.That(rig.Place(Part.FR, new Vector2Int(1, -1)), Is.True);
        Assert.That(firstRate, Is.GreaterThan(baseRate));
        Subject42GoldenPathTests.AssertDirectedCacheEquivalent(rig);
        float twoRate = rig.RateFactor(gun);
        Assert.That(twoRate - firstRate, Is.EqualTo(firstRate - baseRate).Within(.001f));
        Assert.That(rig.Move(first, new Vector2Int(-1, 0)), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(firstRate).Within(.001f), "Moving FR away removes its link.");
        Assert.That(rig.Move(first, new Vector2Int(1, 1)), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(twoRate).Within(.001f));
        build.Grant(Part.Energy);
        Assert.That(rig.Place(Part.Energy, new Vector2Int(-1, 1), 1), Is.True);
        var energy = build.At(new Vector2Int(-1, 1));
        Assert.That(rig.RateFactor(gun), Is.GreaterThan(twoRate), "Adjacent Energy must still boost FR.");
        Subject42GoldenPathTests.AssertDirectedCacheEquivalent(rig);
        Assert.That(rig.Remove(energy), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(twoRate).Within(.001f));
        Assert.That(rig.Remove(first), Is.True);
        Assert.That(rig.RateFactor(gun), Is.EqualTo(firstRate).Within(.001f));
        Subject42GoldenPathTests.AssertDirectedCacheEquivalent(rig);
        Assert.That(rig.Remove(second), Is.True);
        Assert.That(rig.Place(Part.FR, new Vector2Int(1, 1)), Is.True);
        first = build.At(new Vector2Int(1, 1));
        second = build.Reserve.First(item => item.Kind == Part.FR);
        DragModule();
        Assert.That(resolve.Invoke(rig, new object[] { true }), Is.EqualTo(true));
        Assert.That(rig.RateFactor(gun), Is.EqualTo(1.9f).Within(.001f));
        Subject42GoldenPathTests.AssertDirectedCacheEquivalent(rig);
        yield return CheckDirectedWeaponQualityInMvp(station);
    }

    private static IEnumerator CheckDirectedWeaponQualityInMvp(OrbitalStationRuntime station)
    {
        var rig = station.Rig;
        var build = rig.Build;
        var gray = build.Items.Single(item => item.IsWeapon);
        Assert.That(gray.Kind, Is.EqualTo(Part.Pistol));
        Assert.That(gray.Level, Is.EqualTo(1));
        var free = new[] { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down }
            .Where(cell => build.At(cell) == null && build.IsUnlockedCell(cell)).ToArray();
        Assert.That(free.Length, Is.GreaterThanOrEqualTo(2));
        build.Grant(Part.Pistol);
        Assert.That(rig.Place(Part.Pistol, free[0]), Is.True);
        var blue = build.At(free[0]);
        build.Grant(Part.Pistol);
        Assert.That(rig.Place(Part.Pistol, free[1]), Is.True);
        var purple = build.At(free[1]);

        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var pending = typeof(TelekineticRig).GetField("mergeKeep", flags);
        var begin = typeof(TelekineticRig).GetMethod("BeginHold", flags);
        var finish = typeof(TelekineticRig).GetMethod("FinishHold", flags);
        var offer = typeof(TelekineticRig).GetMethod("TryOfferWeaponMerge", flags);
        var resolve = typeof(TelekineticRig).GetMethod("ResolveWeaponMerge", flags);
        var views = (System.Collections.Generic.Dictionary<int, GameObject>)typeof(TelekineticRig)
            .GetField("views", flags).GetValue(rig);
        var bodies = (System.Collections.Generic.Dictionary<int, SpriteRenderer[]>)typeof(TelekineticRig)
            .GetField("weaponBodies", flags).GetValue(rig);
        var scale = views[blue.Id].transform.localScale;
        var beforeSprites = bodies[blue.Id].Select(renderer => renderer.sprite).ToArray();
        var beforeBounds = bodies[blue.Id].Select(renderer => renderer.sprite.bounds.size).ToArray();
        float baseDamage = rig.BaseDamage(gray);
        void OfferByUi(TelekineticItem keep, TelekineticItem consume)
        {
            string before = JsonUtility.ToJson(build);
            if (build.Items.Contains(keep))
            {
                begin.Invoke(rig, new object[] { consume, consume.Position, !build.Items.Contains(consume), Vector2.zero });
                finish.Invoke(rig, new object[] { new Vector2(100, 100), keep.Position, true });
            }
            else Assert.That(offer.Invoke(rig, new object[] { keep, consume }), Is.EqualTo(true));
            Assert.That(pending.GetValue(rig), Is.SameAs(keep));
            var countText = (string)typeof(TelekineticRig).GetMethod("MergeGridCountText", flags).Invoke(rig, null);
            int weapons = build.Items.Count(item => item.IsWeapon);
            if (build.Items.Contains(consume))
                Assert.That(countText, Does.Contain($"{weapons} \u2192 {weapons - 1}"));
            else Assert.That(countText, Is.Null);
            Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before));
        }
        void MergeByUi(TelekineticItem keep, TelekineticItem consume)
        {
            OfferByUi(keep, consume);
            Assert.That(resolve.Invoke(rig, new object[] { true }), Is.EqualTo(true));
            Assert.That(pending.GetValue(rig), Is.Null);
            Assert.That(build.Items.Contains(consume) || build.Reserve.Contains(consume), Is.False);
        }
        OfferByUi(blue, purple);
        yield return Capture("weapon-merge-confirm");
        Assert.That(resolve.Invoke(rig, new object[] { false }), Is.EqualTo(false));
        Assert.That(blue.Level, Is.EqualTo(1));
        Assert.That(purple.Level, Is.EqualTo(1));
        Assert.That(build.Items.Contains(purple), Is.True);
        MergeByUi(blue, build.Grant(Part.Pistol));
        Assert.That(blue.Level, Is.EqualTo(2));
        MergeByUi(purple, build.Grant(Part.Pistol));
        var stock = build.Grant(Part.Pistol);
        MergeByUi(stock, build.Grant(Part.Pistol));
        MergeByUi(purple, stock);
        Assert.That(purple.Level, Is.EqualTo(3));
        Assert.That(rig.BaseDamage(blue), Is.EqualTo(baseDamage * 1.8f).Within(.001f));
        Assert.That(rig.BaseDamage(purple), Is.EqualTo(baseDamage * 3.24f).Within(.001f));
        Assert.That(views[blue.Id].transform.localScale, Is.EqualTo(scale));
        Assert.That(bodies[blue.Id].Select(renderer => renderer.sprite).ToArray(), Is.Not.EqualTo(beforeSprites));
        Assert.That(bodies[blue.Id].Select(renderer => renderer.sprite.bounds.size).ToArray(), Is.EqualTo(beforeBounds));
        Assert.That(build.ValidateInventory(), Is.True);
        Subject42GoldenPathTests.AssertDirectedCacheEquivalent(rig);
        rig.CancelSelection();
        foreach (var row in Object.FindObjectsByType<TelekineticStockRow>(FindObjectsSortMode.None))
        {
            var label = row.GetComponentInChildren<TMP_Text>();
            if (label != null) UnityEngine.Debug.Log($"[QualityStock] {label.text}: font={label.font?.name}, material={label.fontSharedMaterial?.name}, atlas={label.font?.atlasTexture?.name}, materialTex={label.fontSharedMaterial?.mainTexture?.name}");
        }
        var mesh = (Mesh)typeof(TelekineticStructureView).GetField("chassisMesh", flags).GetValue(rig.StructureView);
        Assert.That(mesh.colors32, Does.Contain(new Color32(94, 177, 255, 255)), "Blue socket must have a distinct visible grade color");
        Assert.That(mesh.colors32, Does.Contain(new Color32(197, 137, 255, 255)), "Purple socket must have a distinct visible grade color");
        yield return Capture("weapon-quality-board");
        int shots = rig.ShotsFired;
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(() => rig.ShotsFired > shots);
        yield return Capture("weapon-quality-combat");
    }

    private static void CheckConstructorPreviewLanguage(TelekineticRig rig)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var language = LocalizationService.Instance;
        language.SetLanguage(GameLanguage.English);
        var part = rig.Build.Reserve.First(item => item.Kind == Part.FR);
        var begin = typeof(TelekineticRig).GetMethod("BeginHold", flags);
        var update = typeof(TelekineticRig).GetMethod("UpdatePreview", flags);
        var title = typeof(TelekineticRig).GetField("previewTitle", flags);
        var valid = typeof(TelekineticRig).GetField("previewValid", flags);
        var moving = typeof(TelekineticRig).GetField("moving", flags);
        var target = new Vector2Int(1, 1);
        begin.Invoke(rig, new object[] { part, part.Position, true, Vector2.zero });
        update.Invoke(rig, new object[] { target });
        Assert.That(valid.GetValue(rig), Is.True);
        Assert.That((string)title.GetValue(rig), Does.Contain("Connected weapons"));
        language.SetLanguage(GameLanguage.Russian);
        update.Invoke(rig, new object[] { target });
        Assert.That((string)title.GetValue(rig), Does.Match(@"[\u0400-\u04FF]"), "Stationary preview must update with language.");
        Assert.That(rig.CancelSelection(), Is.True);
        Assert.That(moving.GetValue(rig), Is.False);
        Assert.That(valid.GetValue(rig), Is.False);
        Assert.That(rig.Build.Reserve.Contains(part), Is.True);
        language.SetLanguage(GameLanguage.English);
    }

    private static void CheckConstructorHoverHints(TelekineticRig rig)
    {
        LocalizationService.Instance.SetLanguage(GameLanguage.English);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var selected = typeof(TelekineticRig).GetField("selected", flags);
        var input = typeof(TelekineticRig).GetMethod("HandleConstructorInput", flags);
        var present = typeof(TelekineticRig).GetMethod("PresentPanel", flags);
        var refresh = typeof(TelekineticRig).GetMethod("RefreshBoard", flags);
        var toUi = typeof(TelekineticRig).GetMethod("ToUi", flags);
        Assert.That(selected, Is.Not.Null);
        var panel = (TelekineticConstructorPanel)typeof(TelekineticRig).GetField("panelView", flags).GetValue(rig);
        Assert.That(panel, Is.Not.Null);
        var status = (TextMeshProUGUI)typeof(TelekineticConstructorPanel).GetField("status", flags).GetValue(panel);
        var gun = rig.Build.Items.Single(item => item.IsWeapon);
        selected.SetValue(rig, gun);
        var empty = TelekineticBuild.Sides.First(p => rig.Build.At(p) == null);
        input.Invoke(rig, new object[] { new Event { type = EventType.MouseDown, button = 0 }, empty, true });
        Assert.That(selected.GetValue(rig), Is.Null, "Clicking an empty cell must dismiss selection.");
        refresh.Invoke(rig, new object[] { rig.Build });
        var locked = new Vector2Int(4, 4);
        Assert.That(rig.Build.IsUnlockedCell(locked), Is.False);
        present.Invoke(rig, new object[] { toUi.Invoke(rig, new object[] { (Vector2)locked }) });
        Assert.That(status.text, Does.Contain("bunker"), "Locked cells should explain where to unlock them.");
        present.Invoke(rig, new object[] { toUi.Invoke(rig, new object[] { (Vector2)empty }) });
        Assert.That(status.text, Does.Contain("Drag"), "Available cells should explain the placement action.");
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator ConstructorInspectionUsesSelectedLanguage()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        yield return new EnterPlayMode();
        yield return SelectVika();
        yield return StartExpedition();
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        Assert.That(station.Interaction.OpenConstructor(), Is.True);
        var rig = station.Rig;
        var language = LocalizationService.Instance;
        var describe = typeof(TelekineticRig).GetMethod("DescribeItem",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(describe, Is.Not.Null);
        string Describe(TelekineticItem part) =>
            (string)describe.Invoke(rig, new object[] { part, rig.Build, null, false });
        language.SetLanguage(GameLanguage.English);
        foreach (var kind in new[] { Part.Frame, Part.DMG, Part.FR, Part.Double, Part.RIC, Part.Energy,
                     Part.Pierce, Part.Splash, Part.Chain, Part.Crit, Part.Slow, Part.Shred, Part.Knock, Part.Echo, Part.Link })
        {
            var part = rig.Build.Grant(kind);
            var description = Describe(part);
            Assert.That(description, Is.Not.Empty, kind.ToString());
            Assert.That(description, Does.Not.Match(@"[\u0400-\u04FF]"), kind.ToString());
            Assert.That(description, Does.Not.StartWith("constructor."), kind.ToString());
        }
        var fr = rig.Build.Reserve.First(item => item.Kind == Part.FR);
        Assert.That(Describe(fr), Does.Contain("Attack rate"));
        language.SetLanguage(GameLanguage.Russian);
        Assert.That(Describe(fr), Does.Match(@"[\u0400-\u04FF]"));
        station.Interaction.CloseConstructor();
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator DirectedMetaPurchasesInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        PlayerPrefs.SetInt("META_DAMAGE_LEVEL", 0);
        PlayerPrefs.SetInt("META_UPGRADE_INVESTED_Damage", 0);
        PlayerPrefs.SetInt("META_ORBITAL_MODULE_LEVEL_Pistol", 1);
        PlayerPrefs.SetInt("META_ORBITAL_MODULE_INVESTED_Pistol", 0);
        PlayerPrefs.SetInt("BunkerStationLevel_Weapon", 3);
        PlayerPrefs.SetInt("META_ORBITAL_MODULE_LEVEL_Saw", 2);
        PlayerPrefs.SetInt("META_ORBITAL_MODULE_INVESTED_Saw", 20);
        yield return new EnterPlayMode();
        yield return SelectVika();
        var meta = MetaProgressionManager.Instance;
        var wallet = CurrencyManager.Instance;
        wallet.AddGoldExact(500 - wallet.TotalGold);
        Assert.That(meta.BuyUpgrade(MetaUpgradeType.Damage), Is.True);
        Assert.That(meta.TryInvestGoldOrbitalModule(OrbitalModuleKind.Pistol, 100, out int paid), Is.True);
        Assert.That(paid, Is.EqualTo(100));
        Assert.That(wallet.TotalGold, Is.EqualTo(300));
        var hub = Object.FindFirstObjectByType<BunkerSelectionSourceHub>();
        CollectionAssert.AreEquivalent(new[] { "Pistol", "Shotgun", "Sniper" },
            hub.Weapons.BuildModel().Entries.Select(entry => entry.Id));
        Assert.That(meta.TryInvestGoldOrbitalModule(OrbitalModuleKind.Saw, 100, out _), Is.False);
        Assert.That(wallet.TotalGold, Is.EqualTo(300), "Retired weapon must not take new gold.");
        Assert.That(meta.GetOrbitalModuleLevel(OrbitalModuleKind.Saw), Is.EqualTo(2));
        Assert.That(meta.GetOrbitalModuleInvestedGold(OrbitalModuleKind.Saw), Is.EqualTo(20));
        yield return StartExpedition();
        AssertMetaDamage();
        yield return NextSector();
        AssertMetaDamage();
    }

    private static void AssertMetaDamage()
    {
        var rig = Object.FindFirstObjectByType<OrbitalStationRuntime>().Rig;
        var gun = rig.Build.Items.Single(item => item.IsWeapon);
        Assert.That(gun.Level, Is.EqualTo(1));
        Assert.That(rig.BaseDamage(gun), Is.EqualTo(rig.Settings(gun).Damage * 1.05f * 1.1f).Within(.001f),
            "Stored global and weapon-class bonuses must apply once to the actual starter shot.");
    }

    [Category("Core"), UnityTest, Timeout(120000)]
    public IEnumerator LockedWeaponsStayOutOfRewardsInMvp()
    {
        OpenStartScreen();
        OrbitalSlotMachine.ClearPending();
        PlayerPrefs.DeleteKey(PermanentGridProgression.SaveKey);
        PlayerPrefs.SetInt("BunkerStationLevel_Weapon", 1);
        yield return new EnterPlayMode();
        yield return SelectVika();
        var hub = Object.FindFirstObjectByType<BunkerSelectionSourceHub>();
        Assert.That(hub.Weapons.BuildModel().Entries.Single(entry => entry.Id == "Sniper").Locked, Is.True);
        CollectionAssert.DoesNotContain(OrbitalSlotMachine.Symbols, OrbitalSlotSymbol.Sniper);
        Assert.That(hub.Weapons.BuildModel().Entries.Single(entry => entry.Id == "Shotgun").Locked, Is.False);
        CollectionAssert.Contains(OrbitalSlotMachine.Symbols, OrbitalSlotSymbol.Shotgun);
        var wallet = CurrencyManager.Instance;
        wallet.AddGoldExact(200 - wallet.TotalGold);
        Assert.That(OrbitalSlotMachine.DebugSpin(wallet, OrbitalSlotSymbol.Sniper,
            OrbitalSlotSymbol.Sniper, OrbitalSlotSymbol.Sniper, out _), Is.False);
        Assert.That(wallet.TotalGold, Is.EqualTo(200));
        // A prize already won by the old version is retained until its type opens.
        PlayerPrefs.SetInt("ORBITAL_SLOT_PENDING", 11);
        yield return StartExpedition();
        var run = RunStateManager.Instance;
        var build = run.OrbitalStationState.Telekinetic;
        Assert.That(OrbitalSlotMachine.Pending, Is.EqualTo(OrbitalSlotSymbol.Sniper));
        Assert.That(build.Items.Concat(build.Reserve).Any(item => item.Kind == Part.Sniper), Is.False);
        var manager = UpgradeManager.Instance;
        Assert.That(manager.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Any(card => card.RewardKind == Card.Sniper), Is.False);
        manager.ShowLevelUpChoices(2);
        Assert.That(manager.DebugCurrentChoices.OfType<OrbitalRewardData>()
            .Any(card => card.RewardKind == Card.Sniper), Is.False);
        yield return ClickReward(0);
        yield return NextSector();
        var state = run.OrbitalStationState;
        Assert.That(UpgradeManager.TryGrantPendingCasinoBonus(state, OrbitalSlotSymbol.Sniper, out _), Is.False);

        // Model the completed station purchase in the isolated profile.
        PlayerPrefs.SetInt("BunkerStationLevel_Weapon", 3);
        CollectionAssert.Contains(OrbitalSlotMachine.Symbols, OrbitalSlotSymbol.Sniper);
        Assert.That(UpgradeManager.Instance.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Any(card => card.RewardKind == Card.Sniper), Is.True);
        Assert.That(UpgradeManager.TryGrantPendingCasinoBonus(state, OrbitalSlotSymbol.Sniper, out var granted), Is.True);
        Assert.That(granted.Telekinetic.Reserve.Any(item => item.Kind == Part.Sniper), Is.True);
        Assert.That(state.Telekinetic.Reserve.Any(item => item.Kind == Part.Sniper), Is.False);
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
            var mask = build.PermanentField;
            Assert.That(build.HasPermanentField, Is.True);
            Assert.That(run.AnomalyInventory.IsEmpty, Is.True, "Passing a site must not grant an ability.");
            Assert.That(manager.GetEligibleNormalRewards().Cast<OrbitalRewardData>()
                .Any(card => card.RewardKind == Card.RigExpansion), Is.False);
            if (sector == 3)
                yield return Subject42RewardProgressionTests.CheckChest();
            int commits = 0;
            manager.RewardCommitted += _ => commits++;
            int hands = sector == 3 || sector == 5 ? 2 : 1;
            for (int i = 0; i < hands; i++)
            {
                manager.ShowLevelUpChoices(++level);
                var choices = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
                Assert.That(choices.Length, Is.EqualTo(3));
                Assert.That(choices.Select(c => c.RewardKind).Distinct().Count(), Is.EqualTo(3));
                Assert.That(choices.Any(card => card.RewardKind == Card.RigExpansion), Is.False);
                var index = System.Array.FindIndex(choices, card => OrbitalRewardProvider.GetRigPart(card.RewardKind).HasValue);
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                var promised = OrbitalRewardProvider.GetRigPart(choices[index].RewardKind).Value;
                var levels = build.Items.Concat(build.Reserve).ToDictionary(item => item.Id, item => item.Level);
                yield return ClickReward(index);
                Assert.That(commits, Is.EqualTo(i + 1));
                Assert.That(build.PermanentField, Is.EqualTo(mask));
                AssertNewPart(build, levels, promised);
                Assert.That(build.ValidateInventory(), Is.True);
            }
            if (sector < 5) yield return NextSector();
        }
    }
}
#endif
