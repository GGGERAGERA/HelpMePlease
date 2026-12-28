#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[Category("Core")]
public sealed class Subject42RewardProgressionTests
{
    [SetUp]
    public void PreservePreferences() => CoreTestSupport.PreservePreferences();

    [UnitySetUp]
    public IEnumerator BeginRun() => CoreTestSupport.BeginRun();

    [UnityTearDown]
    public IEnumerator Cleanup() => CoreTestSupport.CleanupPlayMode();

    [UnityTest]
    public IEnumerator LevelUpDisplaysAndGrantsTheClickedCard()
    {
        UpgradeManager.Instance.ShowLevelUpChoices(2);
        yield return RewardScenarioAssertions.ClickDisplayedCardAndVerifyGrant();
    }

    [UnityTest]
    public IEnumerator FullFieldCardDetailTracksFreePlacementWithoutChangingEligibility()
    {
        var state = OrbitalRunState.CreateDefault(42);
        state.EnableTelekineticRig();
        var build = state.Telekinetic;
        Assert.That(build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
        // Fill the sides before the corners so each placement is connected.
        foreach (var cell in new[] { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left,
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1), new Vector2Int(-1, 1) })
            if (build.At(cell) == null) Assert.That(build.Place(TelekineticPart.Pistol, cell), Is.True);
        Assert.That(build.Items.Count, Is.EqualTo(8));

        var locale = LocalizationService.Instance;
        var originalLanguage = locale.CurrentLanguage;
        const string weaponLevelKey = "BunkerStationLevel_Weapon";
        var hadWeaponLevel = PlayerPrefs.HasKey(weaponLevelKey);
        int originalWeaponLevel = PlayerPrefs.GetInt(weaponLevelKey);
        var manager = UpgradeManager.Instance;
        var provider = (OrbitalRewardProvider)typeof(UpgradeManager).GetField("orbitalRewardProvider",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(manager);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var detail = typeof(OrbitalRewardData).GetField("CardDetail", flags);
        var description = typeof(OrbitalRewardData).GetField("CompactDescription", flags);
        var view = Object.FindFirstObjectByType<UpgradePanelView>(FindObjectsInactive.Include).CardViews[0];
        var detailLabel = (TMP_Text)typeof(UpgradeCardView).GetField("rewardDetailLabel", flags).GetValue(view);
        var descriptionLabel = (TMP_Text)typeof(UpgradeCardView).GetField("descriptionText", flags).GetValue(view);
        OrbitalRewardData Card(OrbitalRewardKind kind) => provider.GetEligibleNormalRewards(state, new RunItemSlots())
            .OfType<OrbitalRewardData>().Single(card => card.RewardKind == kind);
        try
        {
            PlayerPrefs.SetInt(weaponLevelKey, 1);
            Assert.That(provider.GetEligibleNormalRewards(state, new RunItemSlots()).OfType<OrbitalRewardData>()
                .Any(card => card.RewardKind == OrbitalRewardKind.Sniper), Is.False);
            string before = JsonUtility.ToJson(build);
            foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
            {
                locale.SetLanguage(language);
                string expected = language == GameLanguage.Russian ? "В запас" : "To reserve";
                var pistol = Card(OrbitalRewardKind.Pistol);
                Assert.That(detail.GetValue(pistol), Is.EqualTo(expected));
                Assert.That(description.GetValue(pistol), Is.EqualTo(locale.Get("reward.rig.card.Pistol")));
                view.Setup(pistol, null);
                Assert.That(detailLabel.text, Is.EqualTo($"1 × 1 · {expected}"));
                var category = (TMP_Text)typeof(UpgradeCardView).GetField("rewardTypeLabel", flags).GetValue(view);
                Assert.That(category.text, Does.Contain("I + I"));
                view.Setup(Card(OrbitalRewardKind.Shotgun), null);
                Assert.That(category.text, Does.Not.Contain("I + I"));
                view.Setup(pistol, null);
                Assert.That(descriptionLabel.text, Is.EqualTo(locale.Get("reward.rig.card.Pistol")));
                Assert.That(detail.GetValue(Card(OrbitalRewardKind.Shotgun)), Is.EqualTo(expected));
                Assert.That(detail.GetValue(Card(OrbitalRewardKind.FireRateLink)), Is.EqualTo(expected));
            }
            Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before), "Showing cards must not change the layout.");
            Assert.That(build.Stow(build.At(new Vector2Int(-1, 1))), Is.True);
            var pistolWithSpace = Card(OrbitalRewardKind.Pistol);
            Assert.That(detail.GetValue(pistolWithSpace), Is.Null);
            view.Setup(pistolWithSpace, null);
            Assert.That(detailLabel.text, Is.EqualTo("1 × 1"));
            Assert.That(detail.GetValue(Card(OrbitalRewardKind.FireRateLink)), Is.Null);
            Assert.That(detail.GetValue(Card(OrbitalRewardKind.Shotgun)), Is.EqualTo("To reserve"));
            PlayerPrefs.SetInt(weaponLevelKey, 3);
            Assert.That(detail.GetValue(Card(OrbitalRewardKind.Sniper)), Is.EqualTo("To reserve"));
        }
        finally
        {
            view.Setup(null, null);
            locale.SetLanguage(originalLanguage);
            if (hadWeaponLevel) PlayerPrefs.SetInt(weaponLevelKey, originalWeaponLevel);
            else PlayerPrefs.DeleteKey(weaponLevelKey);
        }
        yield return null;
    }

    [UnityTest]
    public IEnumerator EarlyModuleOfferAndConnectedCadence()
    {
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        var build = station.State.Telekinetic;
        Assert.That(build.HasPermanentField, Is.True);
        var manager = UpgradeManager.Instance;
        var provider = (OrbitalRewardProvider)typeof(UpgradeManager).GetField("orbitalRewardProvider", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(manager);
        for (int i = 0; i < 12; i++)
        {
            var offer = provider.BuildChoices(3, station.State, RunStateManager.Instance.ItemSlots, false, 1).OfType<OrbitalRewardData>();
            Assert.That(offer.Any(o => o.RewardKind is OrbitalRewardKind.DamageLink or OrbitalRewardKind.FireRateLink), Is.True, "The early offer must contain an immediate meaningful amplifier from the legal pool.");
        }
        // Acquire the actual booster through the real level-up card(s), not a debug grant.
        IEnumerator PickAmplifier(int level, bool first)
        {
            manager.ShowLevelUpChoices(level);
            yield return CoreTestSupport.Await(() => manager.DebugCurrentChoices.Count == 3);
            var selected = manager.DebugCurrentChoices.OfType<OrbitalRewardData>().Single(o => first ?
                o.RewardKind is OrbitalRewardKind.DamageLink or OrbitalRewardKind.FireRateLink : o.RewardKind == OrbitalRewardKind.FireRateLink);
            var panel = Object.FindFirstObjectByType<UpgradePanelView>();
            var card = panel.GetComponentsInChildren<UpgradeCardView>().Single(view => view.GetComponentsInChildren<TMP_Text>().Any(label => label.text == LocalizationService.Instance.Get(selected.upgradeName)));
            yield return CoreTestSupport.Await(() => card.GetComponent<Button>().IsInteractable());
            card.GetComponent<Button>().onClick.Invoke();
            yield return RewardScenarioAssertions.FinishReward();
            Assert.That(build.Reserve.Any(i => i.Kind == OrbitalRewardProvider.GetRigPart(selected.RewardKind)), Is.True);
        }
        yield return PickAmplifier(3, true);
        Assert.That(RunMessageService.Instance.View.GetComponentsInChildren<TMP_Text>(true).Any(label => label.text == LocalizationService.Instance.Get("reward.firstModule.title")), Is.True, "Give the TAB connection hint on the first module, without forcing a constructor.");
        if (!build.Reserve.Any(i => i.Kind == TelekineticPart.FR)) yield return PickAmplifier(4, false);
        Assert.That(build.Reserve.Any(i=>i.Kind==TelekineticPart.FR), Is.True);
        Assert.That(build.HasUnreviewedReservePart, Is.True, "A real reward must ask the player to review the reserve.");
        var hint = Object.FindFirstObjectByType<ConstructorHudHint>();
        Assert.That(hint, Is.Not.Null);
        var tab = (Button)typeof(ConstructorHudHint).GetField("button", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(hint);
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(tab.interactable, Is.True);
        Assert.That(tab.targetGraphic.color.g, Is.GreaterThan(.5f));
        Directory.CreateDirectory("Artifacts/GeneratedQA/ConstructorNeon");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ConstructorNeon/tab-attention.png");
        yield return null;
        var gun = build.Items.Single(i => i.Kind == TelekineticPart.Pistol);
        var combat = (ProductionOrbitalCombatAdapter)station.Combat;
        int CountShots()
        {
            station.enabled = false;
            int fired = 0;
            void Count(long id, int weapon, Vector2 direction) { if (weapon == gun.Id) fired++; }
            combat.DebugClearProjectiles();
            combat.ProjectileSpawned += Count;
            try
            {
                gun.ShotRemaining = 0;
                Vector2 target = (Vector2)PlayerRuntimeReference.PlayerTransform.position + Vector2.right * 6f;
                for (int tick = 0; tick < 88; tick++) station.Rig.TickDirected(.05f, target, true);
                return fired;
            }
            finally { combat.ProjectileSpawned -= Count; combat.DebugClearProjectiles(); station.enabled = true; }
        }
        int before = CountShots();
        Assert.That(before, Is.GreaterThan(0));
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        var cell = new[] { Vector2Int.left,Vector2Int.right,Vector2Int.up,Vector2Int.down }.Select(d=>gun.Position+d).First(p => build.CanPlace(TelekineticPart.FR,p));
        Assert.That(station.Rig.Place(TelekineticPart.FR,cell), Is.True);
        Assert.That(TelekineticBuild.Adjacent(gun,build.At(cell)), Is.True);
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        Assert.That(build.HasUnreviewedReservePart, Is.False, "Closing the constructor acknowledges the reserve.");
        yield return new WaitForSecondsRealtime(.15f);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ConstructorNeon/tab-reviewed.png");
        yield return null;
        int after = CountShots();
        Assert.That(after, Is.GreaterThanOrEqualTo(Mathf.CeilToInt(before*1.3f)), "Actual production projectile cadence must visibly change on connection.");
        Debug.Log($"[Early module QA] same pistol, same aim, 4.4s: {before} projectiles before, {after} after adjacent FR.");
    }

    [UnityTest]
    public IEnumerator DirectedConstructorStockAndHoverCapture()
    {
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        var rig = station.Rig;
        Assert.That(rig.UsesDirectedAim, Is.True);
        Assert.That(rig.Build.HasPermanentField, Is.True);
        rig.Build.Grant(TelekineticPart.Pistol);
        rig.Build.Grant(TelekineticPart.FR);
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        yield return null;
        Canvas.ForceUpdateCanvases();
        var rows = Object.FindObjectsByType<TelekineticStockRow>(FindObjectsSortMode.None);
        Assert.That(rows.Length, Is.GreaterThanOrEqualTo(2));
        TelekineticItem Item(TelekineticStockRow row) => (TelekineticItem)typeof(TelekineticStockRow).GetProperty("Item", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(row);
        var weapon = rows.Single(row => Item(row) != null && Item(row).IsWeapon);
        var module = rows.Single(row => Item(row) != null && !Item(row).IsWeapon);
        Directory.CreateDirectory("Artifacts/GeneratedQA/ConstructorNeon");
        var panel = Object.FindFirstObjectByType<TelekineticConstructorPanel>();
        Assert.That(panel, Is.Not.Null);
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        T Read<T>(Object target, string field) => (T)target.GetType().GetField(field, hidden).GetValue(target);
        Assert.That(Read<TMP_Text>(panel, "size").gameObject.activeSelf, Is.False);
        Assert.That(Read<TMP_Text>(panel, "angle").gameObject.activeSelf, Is.False);
        Assert.That(Read<Button>(panel, "rotate").gameObject.activeSelf, Is.False);
        foreach (var row in new[] { weapon, module })
        {
            var frame = row.GetComponent<Image>();
            Assert.That(frame.fillCenter, Is.False);
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(frame.sprite, out string guid, out long spriteId), Is.True);
            Assert.That(guid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"));
            Assert.That(spriteId, Is.EqualTo(5226088587699745793L));
            var hover = Read<GameObject>(row, "hover");
            typeof(TelekineticStockRow).GetMethod("Present", hidden).Invoke(row, new object[] { Item(row), null, null });
            Assert.That(hover.activeSelf, Is.True);
            var lit = hover.transform.Find("HoverFrame").GetComponent<Image>();
            Assert.That(lit.sprite, Is.SameAs(frame.sprite));
            Assert.That(lit.color.grayscale, Is.GreaterThan(frame.color.grayscale + .2f));
            typeof(TelekineticStockRow).GetMethod("Present", hidden).Invoke(row, new object[] { null, null, null });
            Assert.That(hover.activeSelf, Is.False);
        }
        var close = Read<Button>(panel, "close");
        Assert.That(close, Is.TypeOf<PixelMenuButton>());
        Assert.That(close.transition, Is.EqualTo(Selectable.Transition.ColorTint));
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(((Image)close.targetGraphic).sprite, out string closeGuid, out long closeId);
        Assert.That(closeGuid, Is.EqualTo("3913b1f1fea8fa14db133feab25f3250"));
        Assert.That(closeId, Is.EqualTo(1787446774L));
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        close.OnPointerEnter(pointer);
        yield return new WaitForSecondsRealtime(.15f);
        Assert.That(close.targetGraphic.canvasRenderer.GetColor().grayscale, Is.GreaterThan(close.colors.normalColor.grayscale + .3f));
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ConstructorNeon/after-hover.png");
        yield return new WaitForSecondsRealtime(.15f);
        close.OnPointerExit(pointer);
        yield return new WaitForSecondsRealtime(.15f);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ConstructorNeon/after.png");
        yield return new WaitForSecondsRealtime(.15f);
        Assert.That(Item(weapon).Kind, Is.EqualTo(TelekineticPart.Pistol));
        string expectedPistol = LocalizationService.Instance.Get("bunker.module_name.pistol");
        Assert.That(weapon.GetComponentsInChildren<TMP_Text>().Any(label => label.text == expectedPistol), Is.True, "Visible stock item uses the localized pistol name.");
        Assert.That(Item(module).Kind, Is.EqualTo(TelekineticPart.FR));
        Assert.That(module.GetComponentsInChildren<TMP_Text>().Any(label => label.text == LocalizationService.Instance.Get("bunker.module_name.fr")), Is.True);
        // Exercise the same drag handler used by left mouse down on reserve items.
        var heldItem = Item(weapon);
        var beginHold = typeof(TelekineticRig).GetMethod("BeginHold", hidden);
        beginHold.Invoke(rig, new object[] { heldItem, heldItem.Position, true, new Vector2(220, 200) });
        yield return null;
        yield return new WaitForSecondsRealtime(.15f);
        var legal = Read<System.Collections.Generic.HashSet<Vector2Int>>(rig, "legalDropTargets");
        var previewDrop = typeof(TelekineticBuild).GetMethod("PreviewDrop", hidden);
        var expected = new System.Collections.Generic.HashSet<Vector2Int>();
        int radius = rig.Build.AvailableRadius;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++)
        {
            var cell = new Vector2Int(x, y);
            if (rig.Build.IsUnlockedCell(cell) && (bool)previewDrop.Invoke(rig.Build,
                new object[] { heldItem, cell, heldItem.QuarterTurns, heldItem.AimSteps, null })) expected.Add(cell);
        }
        Assert.That(expected.Count, Is.Positive);
        Assert.That(legal.SetEquals(expected), Is.True, "Drag highlights must match the actual legal placement preview.");
        Assert.That(legal.Contains(Vector2Int.zero), Is.False);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/ConstructorNeon/drag-legal.png");
        yield return null;
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
    }
    [UnityTest]
    public IEnumerator WorldLootChestReelGrantsExactlyTheStoppedReward() => CheckChest();

    internal static IEnumerator CheckChest()
    {
        BunkerDebugTools.SetGameView1600();
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        var manager = UpgradeManager.Instance;
        UpgradeData committed = null;
        int commits = 0;
        manager.DebugRewardCommitted += reward => { committed = reward; commits++; };
        var before = RewardScenarioAssertions.CaptureStation(station.State);
        var bodyLevels = manager.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
            .Where(reward => reward.BodyUpgrade != null)
            .ToDictionary(reward => reward.BodyUpgrade,
                reward => RunStateManager.Instance.ItemSlots.GetLevel(reward.BodyUpgrade));
        var sector = Object.FindFirstObjectByType<ProductionExplorationSectorController>();
        var chest = WorldLootChestSpawner.SpawnChest(sector.Config.WorldLootChestPrefab, Vector2.zero);
        Assert.That(chest, Is.Not.Null);
        chest.Interact();
        Assert.That(chest.State, Is.EqualTo(WorldLootChest.ChestState.Opening));
        chest.NotifyOpeningAnimationComplete();
        var reel = Object.FindFirstObjectByType<WorldLootRewardReel>();
        Assert.That(reel, Is.Not.Null);
        var stop = reel.GetComponentsInChildren<Button>(true).Single();
        yield return CoreTestSupport.Await(() => stop.isActiveAndEnabled && stop.interactable);
        Assert.That(WorldLootRewardReel.IsActive, Is.True);
        Assert.That(manager.IsRewardQueueIdle, Is.False);
        Assert.That(Time.timeScale, Is.GreaterThan(0f), "The reel is nonmodal.");
        station.TestRigAimWorld = (Vector2)station.Owner.Transform.position + Vector2.right * 10;
        var gun = station.Rig.Build.Items.First(i => i.Kind == TelekineticPart.Pistol);
        int beforeSpin = station.Rig.ShotsFired;
        gun.ShotRemaining = 0;
        yield return new WaitForSecondsRealtime(.35f);
        Assert.That(station.Rig.ShotsFired, Is.GreaterThan(beforeSpin), "Chest reel must not stop automatic fire.");
        station.TestRigAimWorld = null;
        Directory.CreateDirectory("Artifacts/GeneratedQA/FirstCleanup");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/FirstCleanup/chest-reel.png");
        yield return null;
        stop.onClick.Invoke();
        yield return CoreTestSupport.Await(() => WorldLootRewardReel.LastStoppedUpgrade != null);
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/FirstCleanup/chest-result.png");
        var stopped = WorldLootRewardReel.LastStoppedUpgrade as OrbitalRewardData;
        Assert.That(stopped, Is.Not.Null);
        Assert.That(WorldLootRewardReel.LastClaimedUpgrade, Is.SameAs(stopped));
        yield return RewardScenarioAssertions.FinishReward();
        Assert.That(committed, Is.SameAs(stopped));
        Assert.That(commits, Is.EqualTo(1));
        RewardScenarioAssertions.AssertGranted(stopped, before,
            stopped.BodyUpgrade != null ? bodyLevels[stopped.BodyUpgrade] : 0);
        Assert.That(WorldLootRewardReel.IsActive, Is.False);
    }

    [UnityTest]
    public IEnumerator EnemyDeathsUpdateHudAndWeightedRewardsExactlyOnce()
    {
        BunkerDebugTools.SetGameView1600();
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        foreach (var enemy in EnemyHealth.ActiveInstances.ToArray())
            Object.Destroy(enemy.gameObject);
        yield return null;

        var stats = RunStatsManager.Instance;
        var run = RunStateManager.Instance;
        int sceneKills = stats.Kills;
        int totalKills = run.GetCurrentRunKills();
        float rewardUnits = stats.KillRewardUnits;

        // Outside the local anomaly: only the explicit golden multiplier applies.
        var ordinaryObject = new GameObject("Ordinary kill regression");
        ordinaryObject.transform.position = new Vector3(10000f, 10000f);
        ordinaryObject.AddComponent<EnemyIdentity>();
        var ordinary = ordinaryObject.AddComponent<EnemyHealth>();
        ordinary.TakeDamage(float.MaxValue, Vector2.zero);
        ordinary.TakeDamage(float.MaxValue, Vector2.zero);

        var goldenObject = new GameObject("Golden kill regression");
        goldenObject.transform.position = ordinaryObject.transform.position;
        goldenObject.AddComponent<EnemyIdentity>();
        var golden = goldenObject.AddComponent<EnemyHealth>();
        goldenObject.AddComponent<GoldenEnemyModifier>().Apply(1f, 3f);
        golden.TakeDamage(float.MaxValue, Vector2.zero);
        golden.TakeDamage(float.MaxValue, Vector2.zero);

        Assert.That(stats.Kills, Is.EqualTo(sceneKills + 2));
        Assert.That(stats.KillRewardUnits, Is.EqualTo(rewardUnits + 4f).Within(0.001f));
        Assert.That(run.GetCurrentRunKills(), Is.EqualTo(totalKills + 2));

        var hud = Object.FindFirstObjectByType<HUDManager>();
        var counter = (HudIconNumber)new SerializedObject(hud)
            .FindProperty("killsCounter").objectReferenceValue;
        var label = counter.GetComponentInChildren<TMP_Text>(true);
        yield return CoreTestSupport.Await(() => label.text == (totalKills + 2).ToString());
        Assert.That(label.isActiveAndEnabled, Is.True);
        Assert.That(label.canvas.isActiveAndEnabled, Is.True);
        Directory.CreateDirectory("Artifacts/GeneratedQA/FirstCleanup");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/FirstCleanup/kill-counter.png");
        yield return null;

        run.CommitCurrentSceneStats();
        run.CommitCurrentSceneStats();
        Assert.That(run.GetCurrentRunKills(), Is.EqualTo(totalKills + 2),
            "Committing the same scene twice must not duplicate kills.");
    }

}

public static class RewardScenarioAssertions
{
    // Rig rewards change the build directly, independently of the ring revision.
    public static (int Revision, int Reserve, int Radius) CaptureStation(OrbitalRunState state) =>
        (state.Revision, state.Telekinetic?.Reserve.Count ?? 0, state.Telekinetic?.AvailableRadius ?? 0);

    // Shared by the normal anomaly scenario; clicks the authored UI, not a substitute grant.
    public static IEnumerator ClickDisplayedCardAndVerifyGrant()
    {
        var manager = UpgradeManager.Instance;
        Assert.That(manager.DebugCurrentChoices, Has.Count.EqualTo(3));
        var choices = manager.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
        var panel = Object.FindFirstObjectByType<UpgradePanelView>();
        Assert.That(panel, Is.Not.Null);
        var cards = panel.GetComponentsInChildren<UpgradeCardView>()
            .Where(card => card.isActiveAndEnabled).ToArray();
        Assert.That(cards, Has.Length.EqualTo(choices.Length));
        yield return CoreTestSupport.Await(() => cards.All(card => card.GetComponent<Button>().IsInteractable()));
        foreach (var choice in choices)
            Assert.That(cards.Count(card => ShowsTitle(card, choice)), Is.EqualTo(1), choice.upgradeName);
        var selected = choices[0];
        var clickedCard = cards.Single(card => ShowsTitle(card, selected));
        UpgradeData committed = null;
        int commits = 0;
        manager.DebugRewardCommitted += reward => { committed = reward; commits++; };
        var before = CaptureStation(Object.FindFirstObjectByType<OrbitalStationRuntime>().State);
        int bodyLevel = selected.BodyUpgrade != null
            ? RunStateManager.Instance.ItemSlots.GetLevel(selected.BodyUpgrade) : 0;
        clickedCard.GetComponent<Button>().onClick.Invoke();
        yield return FinishReward();
        Assert.That(committed, Is.SameAs(selected));
        Assert.That(commits, Is.EqualTo(1));
        AssertGranted(selected, before, bodyLevel);
    }

    private static bool ShowsTitle(UpgradeCardView card, UpgradeData reward) =>
        card.GetComponentsInChildren<TMP_Text>().Any(label =>
        {
            label.ForceMeshUpdate();
            return label.GetParsedText() == LocalizationService.EnsureExists().Get(reward.upgradeName);
        });

    public static IEnumerator FinishReward()
    {
        var station = Object.FindFirstObjectByType<OrbitalStationRuntime>();
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!UpgradeManager.Instance.IsRewardQueueIdle && Time.realtimeSinceStartup < deadline)
        {
            var state = station.RewardFlow.State;
            if (station.RewardFlow.IsAwaitingConstructor)
            {
                Assert.That(station.InputOwner.IsConstructing, Is.True);
                Assert.That(station.InputOwner.TryToggleConstructor(), Is.True, "Tab must close the reward constructor.");
            }
            else if (state is OrbitalRewardFlowState.RingSelection or OrbitalRewardFlowState.ModuleSelection
                or OrbitalRewardFlowState.DirectMountSelection or OrbitalRewardFlowState.SecondLinkPlacement)
                Assert.That(station.RewardFlow.DebugChooseFirstValidTarget(), Is.True);
            yield return null;
        }
        Assert.That(UpgradeManager.Instance.IsRewardQueueIdle, Is.True, "Reward must finish within 20 seconds.");
    }

    public static void AssertGranted(OrbitalRewardData reward, (int Revision, int Reserve, int Radius) before, int bodyLevel)
    {
        var state = Object.FindFirstObjectByType<OrbitalStationRuntime>().State;
        if (reward.BodyUpgrade != null)
            Assert.That(RunStateManager.Instance.ItemSlots.GetLevel(reward.BodyUpgrade), Is.EqualTo(bodyLevel + 1));
        else if (state.UsesTelekineticRig && OrbitalRewardProvider.GetRigPart(reward.RewardKind) is TelekineticPart part)
        {
            Assert.That(state.Telekinetic.Reserve, Has.Count.EqualTo(before.Reserve + 1));
            Assert.That(state.Telekinetic.Reserve[before.Reserve].Kind, Is.EqualTo(part));
        }
        else if (state.UsesTelekineticRig && reward.RewardKind == OrbitalRewardKind.RigExpansion)
            Assert.That(state.Telekinetic.AvailableRadius, Is.EqualTo(before.Radius + 1));
        else
            Assert.That(state.Revision, Is.GreaterThan(before.Revision), "Committed reward must change station state.");
        Assert.That(state.Validate(out string error), Is.True, error);
    }
}
[Category("Core")]
public sealed class RigModuleRewardTests
{
    [TestCase(TelekineticPart.Pistol, TelekineticPart.Pistol)]
    [TestCase(TelekineticPart.Saw, TelekineticPart.Saw)]
    [TestCase(TelekineticPart.Saw, TelekineticPart.Shotgun)]
    [TestCase(TelekineticPart.Sniper, TelekineticPart.Saw)]
    public void NormalPoolCountsCompatibleWeaponsOnGridAndInReserve(TelekineticPart first, TelekineticPart second)
    {
        var state = OrbitalRunState.CreateDefault(42);
        state.EnableSegmentedOrbit();
        state.Telekinetic = new TelekineticBuild { AvailableRadius = 2 };
        var build = state.Telekinetic;

        // Exercise the common catalogue/normal-roll gate without creating scene services in Edit Mode.
        var gate = typeof(OrbitalRewardProvider).GetMethod("IsInActivePool",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var card = ScriptableObject.CreateInstance<OrbitalRewardData>();
        card.InNormalPool = true;
        bool Offered(OrbitalRewardKind kind)
        {
            card.RewardKind = kind;
            return (bool)gate.Invoke(null, new object[] { card, state });
        }
        try
        {
            Assert.That(OrbitalRewardProvider.GetRigPart(OrbitalRewardKind.RigLink), Is.EqualTo(TelekineticPart.Link));
            Assert.That(OrbitalRewardProvider.GetRigPart(OrbitalRewardKind.LinkPair), Is.Null);
            Assert.That(Offered(OrbitalRewardKind.Pistol), Is.True);
            Assert.That(Offered(OrbitalRewardKind.RigEcho), Is.False);
            build.Grant(TelekineticPart.FR);
            var weapon = build.Grant(first);
            Assert.That(build.Install(weapon, Vector2Int.right), Is.True);
            Assert.That(Offered(OrbitalRewardKind.RigLink), Is.False, "A spare module isn't a second weapon");
            Assert.That(Offered(OrbitalRewardKind.RigEcho), Is.True);
            Assert.That(Offered(OrbitalRewardKind.RigPierce), Is.EqualTo(first != TelekineticPart.Saw));

            build.Grant(second);
            Assert.That(Offered(OrbitalRewardKind.RigLink), Is.True, "A spare weapon can be placed during the pause");
            Assert.That(build.Stow(weapon), Is.True);
            Assert.That(Offered(OrbitalRewardKind.RigLink), Is.True, "Both weapons may be in reserve");
            bool onlySaws = first == TelekineticPart.Saw && second == TelekineticPart.Saw;
            Assert.That(Offered(OrbitalRewardKind.RigPierce), Is.EqualTo(!onlySaws));
            Assert.That(Offered(OrbitalRewardKind.RicochetLink), Is.EqualTo(!onlySaws));
            Assert.That(Offered(OrbitalRewardKind.ContactSize),
                Is.EqualTo(first == TelekineticPart.Saw || second == TelekineticPart.Saw));
            Assert.That(Offered(OrbitalRewardKind.RigCrit), Is.False);
            Assert.That(Offered(OrbitalRewardKind.LinkPair), Is.False);
            state.Telekinetic = null;
            Assert.That(Offered(OrbitalRewardKind.RigLink), Is.False);
        }
        finally { Object.DestroyImmediate(card); }
    }
}

[Category("Core")]
public sealed class CasinoRewardTests
{
    [TestCase(1, TelekineticPart.Pistol, 1)]
    [TestCase(4, TelekineticPart.RIC, 1)]
    [TestCase(5, TelekineticPart.FR, 2)]
    [TestCase(6, TelekineticPart.Frame, 0)]
    [TestCase(9, TelekineticPart.Saw, 1)]
    [TestCase(10, TelekineticPart.Shotgun, 1)]
    [TestCase(11, TelekineticPart.Sniper, 1)]
    public void StoredAndNewWinsUseOnlyTheReserveOrExpansion(int persistedId, TelekineticPart expected, int count)
    {
        var symbol = (OrbitalSlotSymbol)persistedId;
        if (symbol is OrbitalSlotSymbol.Saw or OrbitalSlotSymbol.Expansion || OrbitalSlotMachine.IsWaitingForWeaponUnlock(symbol))
            CollectionAssert.DoesNotContain(OrbitalSlotMachine.Symbols, symbol);
        else CollectionAssert.Contains(OrbitalSlotMachine.Symbols, symbol);
        foreach (bool custom in new[] { false, true })
        {
            var original = OrbitalRunState.CreateDefault(42, custom);
            string before = JsonUtility.ToJson(original);
            Assert.That(UpgradeManager.TryGrantPendingCasinoBonus(original, symbol, out var granted), Is.True);
            Assert.That(JsonUtility.ToJson(original), Is.EqualTo(before));
            Assert.That(granted.UsesTelekineticRig, Is.True);
            granted.EnableTelekineticRig();
            var build = granted.Telekinetic;
            Assert.That(build.Items.Single().Kind, Is.EqualTo(TelekineticPart.Pistol));
            Assert.That(build.Items.Single().Level, Is.EqualTo(1));
            Assert.That(build.AvailableRadius, Is.EqualTo(persistedId == 6 ? 3 : 2));
            Assert.That(build.Reserve.Count, Is.EqualTo(count));
            Assert.That(build.Reserve.All(item => item.Kind == expected && item.Level == 1), Is.True);
            Assert.That(granted.Modules.Count, Is.EqualTo(original.Modules.Count));
            Assert.That(granted.Validate(out string error), Is.True, error);
            var restored = JsonUtility.FromJson<OrbitalRunState>(JsonUtility.ToJson(granted));
            restored.EnableTelekineticRig();
            Assert.That(restored.Validate(out error), Is.True, error);
            Assert.That(JsonUtility.ToJson(restored.Telekinetic), Is.EqualTo(JsonUtility.ToJson(build)));
        }
    }

    [Test]
    public void FullGridDoesNotConsumeAnotherExpansion()
    {
        var state = OrbitalRunState.CreateDefault(42);
        state.EnableTelekineticRig();
        state.Telekinetic.AvailableRadius = TelekineticBuild.Radius;
        string before = JsonUtility.ToJson(state);
        Assert.That(UpgradeManager.TryGrantPendingCasinoBonus(state, OrbitalSlotSymbol.Expansion, out var granted), Is.False);
        Assert.That(granted, Is.Null);
        Assert.That(JsonUtility.ToJson(state), Is.EqualTo(before));
    }

}
#endif
