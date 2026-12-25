#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

[Category("Core")]
public sealed class Subject42TutorialTests
{
    private const string Key = "Subject42.Tutorial.Completed";
    [SetUp] public void Setup()
    {
        if (!PlayerPrefs.IsSandboxActive) PlayerPrefs.BeginSandbox(true);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        BunkerDebugTools.SetGameView1600();
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.DeleteKey(TutorialController.SkipKey);
    }
    [UnityTearDown] public IEnumerator Cleanup()
    {
        Time.captureFramerate = 0;
        Subject42OnboardingTests.EndPlacementDiagnostics();
        var cleanup = CoreTestSupport.CleanupPlayMode();
        while (cleanup.MoveNext()) yield return cleanup.Current;
        PlayerPrefs.EndSandbox();
    }
    [UnityTest, Timeout(240000)] public IEnumerator AllEightStepsPersistAcrossRestartAndReset()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        Subject42OnboardingTests.BeginPlacementDiagnostics("initial tutorial");
        yield return ExerciseTutorial();
    }

    private static IEnumerator ExerciseTutorial()
    {
        Application.runInBackground = true;
        yield return CoreTestSupport.LoadBunker();
        RunSelectionManager.Instance.SelectCharacter(UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterData>(
            "Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        var panels = BunkerContext.Instance.Panels;
        panels.OpenDepthSelect(starter.transform);
        var offer = Object.FindFirstObjectByType<BunkerTrialPanel>();
        Assert.That(offer, Is.Not.Null, "First gate must offer training before the route map.");

        ((Button)new UnityEditor.SerializedObject(offer).FindProperty("startButton").objectReferenceValue).onClick.Invoke();
        yield return CoreTestSupport.Await(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MVP" &&
            Object.FindFirstObjectByType<CharacterSpawner>()?.SpawnedPlayer != null && !SceneTransitionOverlay.IsTransitioning);
        yield return CoreTestSupport.Await(() => TutorialController.Active != null && TutorialController.Active.Player != null);
        Debug.Log("[TutorialTest] Production tutorial ready.");
        var controller = TutorialController.Active;
        Assert.That(RunStateManager.Instance.CurrentSector.SectorNumber, Is.EqualTo(0));
        Assert.That(RunStateManager.Instance.CompletedLevels, Is.Zero);
        Assert.That(controller, Is.Not.Null, "Fresh production sector must start TutorialController.");
        Assert.That(controller.Step, Is.EqualTo(TutorialStep.Movement));
        var seen = new List<TutorialStep> { controller.Step };
        int levelAtExperience = -1;
        controller.StepChanged += step =>
        {
            seen.Add(step);
            // A drop in pickup range can be collected while the screenshot is pending.
            if (step == TutorialStep.Experience) levelAtExperience = ExperienceManager.Instance.CurrentLevel;
            Debug.Log("[TutorialTest] Step=" + step);
        };
        yield return Capture("01-movement");
        var loc = LocalizationService.Instance;
        var originalLanguage = loc.CurrentLanguage;
        var aimCaption = Object.FindFirstObjectByType<TutorialOverlayPresenter>().GetComponentInChildren<TMPro.TextMeshProUGUI>();
        foreach (var lang in new[] { GameLanguage.English, GameLanguage.Russian })
        {
            loc.SetLanguage(lang);
            yield return null;
            yield return null;
            Assert.That(aimCaption.text.ToLowerInvariant(), Does.Contain(lang == GameLanguage.English ? "mouse" : "\u043c\u044b\u0448"), "The first movement prompt must explicitly teach mouse aiming.");
            Assert.That(aimCaption.isActiveAndEnabled, Is.True);
        }
        loc.SetLanguage(originalLanguage);
        // Standing still and merely gaining XP must not complete movement.
        yield return new WaitForSeconds(0.3f);
        Assert.That(controller.Step, Is.EqualTo(TutorialStep.Movement));
        Assert.That(RunFlowController.Instance.IsExitUnlocked, Is.False);
        ExperienceManager.Instance.AddExperience(ExperienceManager.Instance.ExpToNextLevel);
        Assert.That(ExperienceManager.Instance.CurrentLevel, Is.EqualTo(1), "Early exploration XP must wait for the tutorial pickup.");
        Assert.That(UpgradeManager.Instance.IsChoosingUpgrade, Is.False);
        var player = controller.Player;
        var sector = Object.FindFirstObjectByType<ProductionExplorationSectorController>();
        Assert.That(Object.FindFirstObjectByType<WorldEventSpawner>().SpawnedEvents.Count, Is.EqualTo(1));
        Assert.That(ProductionAnomalySite.ActiveSites, Is.Empty);
        Assert.That(sector.PortalPair, Is.Null);
        Assert.That(sector.PropCount, Is.Zero);
        var earlyChest = WorldLootChestSpawner.SpawnChest(sector.Config.WorldLootChestPrefab, (Vector2)player.transform.position + Vector2.up * 4f);
        Assert.That(earlyChest.CanInteract, Is.False, "Early chest must not consume the first weapon mount.");
        earlyChest.Interact();
        Assert.That(earlyChest.State, Is.EqualTo(WorldLootChest.ChestState.Closed));
        var movement = player.GetComponent<CharacterMovement2D>();
        movement.MovementIntent = () => Vector2.right;
        yield return CoreTestSupport.Await(() => controller.Step == TutorialStep.FirstEnemies);
        movement.MovementIntent = () => Vector2.zero;
        Time.captureFramerate = 0;
        Assert.That(EnemyHealth.ActiveInstances.Count, Is.InRange(2, 3));
        yield return Capture("02-enemies");
        // Existing automatic weapon fire owns the kill. No direct health mutation.
        float aimDeadline = Time.realtimeSinceStartup + 20f;
        while (levelAtExperience < 0 && Time.realtimeSinceStartup < aimDeadline)
        {
            var target = EnemyHealth.ActiveInstances.Where(e => e != null)
                .OrderBy(e => (e.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
            if (target != null) controller.Station.TestRigAimWorld = target.transform.position;
            yield return null;
        }
        Assert.That(levelAtExperience, Is.GreaterThanOrEqualTo(0), "Aimed automatic fire must defeat a real tutorial enemy.");
        Assert.That(levelAtExperience, Is.EqualTo(1));
        yield return CoreTestSupport.Await(() => controller.Step != TutorialStep.Experience || controller.FocusTarget != null);
        if (controller.Step == TutorialStep.Experience) yield return Capture("03-xp");
        if (controller.Step == TutorialStep.Experience)
        {
            var pickup = controller.FocusTarget;
            movement.MovementIntent = () => pickup != null ? (Vector2)(pickup.position - player.transform.position).normalized : Vector2.zero;
        }
        yield return CoreTestSupport.Await(() => controller.Step == TutorialStep.FirstReward && UpgradeManager.Instance.IsChoosingUpgrade);
        movement.MovementIntent = () => Vector2.zero;
        Time.captureFramerate = 0;
        Assert.That(ExperienceManager.Instance.CurrentLevel, Is.EqualTo(2));
        var firstCard = controller.RewardPanel.GetComponentInChildren<UpgradeCardView>().GetComponent<Button>();
        yield return CoreTestSupport.Await(firstCard.IsInteractable);
        yield return Capture("04-reward");
        var localization = LocalizationService.Instance;
        var language = localization.CurrentLanguage;
        localization.SetLanguage(GameLanguage.Russian);
        yield return Capture("04-reward-Russian");
        Assert.That(controller.RewardPanel.GetComponentsInChildren<TMPro.TextMeshProUGUI>().All(
            label => !label.isTextOverflowing && !label.isTextTruncated), Is.True, "First reward must fit after changing language.");
        var choices = UpgradeManager.Instance.DebugCurrentChoices.Cast<OrbitalRewardData>().ToArray();
        Assert.That(choices, Is.Not.Empty);
        Assert.That(choices.All(reward => reward.RequiresArenaSelection &&
            OrbitalRewardProvider.GetModuleKind(reward.RewardKind).HasValue && reward.RewardKind != OrbitalRewardKind.LinkPair), Is.True);
        var rig = controller.Station.Rig;
        var installed = rig.Build.Items.Single();
        Assert.That(rig.Build.Reserve, Is.Empty);
        yield return ClickCard();
        Assert.That(controller.Step, Is.EqualTo(TutorialStep.OrbitalPlacement));
        Assert.That(rig.Editing, Is.True);
        var weapon = rig.Build.Reserve.Single();
        Assert.That(weapon.IsWeapon, Is.True);
        Assert.That(weapon.Kind, Is.EqualTo(OrbitalRewardProvider.GetRigPart(choices[0].RewardKind)));
        yield return Capture("05-mount");
        // A rig card commits once, before placement. Reject occupied cells without losing the prize.
        Assert.That(rig.Place(weapon.Kind, Vector2Int.zero), Is.False);
        Assert.That(rig.Build.Reserve.Single(), Is.SameAs(weapon));
        Assert.That(rig.Place(weapon.Kind, -installed.Position), Is.True);
        Assert.That(controller.Station.InputOwner.TryToggleConstructor(), Is.True);
        yield return CoreTestSupport.Await(() => controller.Step == TutorialStep.SectorGoal);
        Assert.That(rig.Build.Items, Is.EquivalentTo(new[] { installed, weapon }));
        Assert.That(rig.Build.Reserve, Is.Empty);
        Assert.That(earlyChest.CanInteract, Is.False, "Level 0 must not introduce extra rewards.");
        Object.Destroy(earlyChest.gameObject);
        yield return Capture("06-sector");
        var caption = Object.FindFirstObjectByType<TutorialOverlayPresenter>().GetComponentInChildren<TMPro.TextMeshProUGUI>();
        foreach (var choice in new[] { GameLanguage.English, GameLanguage.Russian })
        {
            localization.SetLanguage(choice);
            yield return Capture("06-sector-" + choice);
            Assert.That(caption.isActiveAndEnabled, Is.True);
            Assert.That(caption.text, Does.Contain(choice == GameLanguage.English ? "Orbital Relay" : "реле"));
            Assert.That(Object.FindFirstObjectByType<RunRouteProgressView>().GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                .Select(label => label.text), Does.Contain(localization.Get("run.tutorialSectorLabel")));
        }
        localization.SetLanguage(language);
        Assert.That(controller.TargetEvent, Is.Not.Null);
        var relay = controller.TargetEvent;
        var phases = new HashSet<OrbitalRelayPhase>();
        relay.PhaseChanged += phase => phases.Add(phase);
        player.GetComponent<Rigidbody2D>().position = relay.transform.position;
        Time.captureFramerate = 30;
        movement.MovementIntent = () => relay != null && !relay.IsCompleted
            ? OrbitalRelayBotSteering.GetDesiredMovement(relay, controller.Station, player.GetComponent<Rigidbody2D>().position) : Vector2.zero;
        yield return CoreTestSupport.Await(() => controller.Step == TutorialStep.FirstEvent);
        yield return Capture("07-event");
        float deadline = Time.realtimeSinceStartup + 75f;
        while (!UpgradeManager.Instance.IsChoosingUpgrade && Time.realtimeSinceStartup < deadline)
        {
            if (relay != null && relay.ActiveNode != null)
                controller.Station.TestRigAimWorld = relay.ActiveNode.transform.position;
            yield return null;
        }
        Assert.That(UpgradeManager.Instance.IsChoosingUpgrade, Is.True,
            $"Relay must open a reward. Phase={relay?.Snapshot.Phase}, nodes={relay?.Snapshot.StabilizationActivations}, tutorial={controller.Step}");
        deadline = Time.realtimeSinceStartup + 20f;
        Assert.That(controller.GoalCompleted, Is.False, "Exit waits for the relay Upgrade queue.");
        int reserveBeforeRelay = rig.Build.Reserve.Count;
        yield return ClickCard();
        Assert.That(rig.Editing, Is.False, "Normal Relay reward must not force the constructor.");
        yield return CoreTestSupport.Await(() => UpgradeManager.Instance.IsRewardQueueIdle);
        Assert.That(rig.Build.Reserve.Count, Is.EqualTo(reserveBeforeRelay + 1));
        while (controller.Step != TutorialStep.Exit && Time.realtimeSinceStartup < deadline) yield return null;
        movement.MovementIntent = () => Vector2.zero;
        Time.captureFramerate = 0;
        Assert.That(phases, Does.Contain(OrbitalRelayPhase.Stabilization));
        Assert.That(phases, Does.Contain(OrbitalRelayPhase.Transition));
        Assert.That(phases, Does.Contain(OrbitalRelayPhase.Bonus));
        Assert.That(controller.Step, Is.EqualTo(TutorialStep.Exit), "Actual orbital contacts, Bonus and resolved Upgrade must unlock exit.");
        Assert.That(RunFlowController.Instance.IsExitUnlocked, Is.True);
        Assert.That(RunStateManager.Instance.ThreatValue, Is.Zero);
        Assert.That(UpgradeManager.Instance.IsRewardQueueIdle, Is.True, "Relay Upgrade must be resolved before exit.");
        yield return Capture("08-exit");
        Subject42OnboardingTests.SetPlacementPhase("transition to sector 1");
        player.GetComponent<Rigidbody2D>().position = controller.FocusTarget.position;
        yield return CoreTestSupport.Await(() => PlayerPrefs.GetInt(Key, 0) == 1);
        Assert.That(seen.Distinct().ToArray(), Is.EqualTo(new[] {
            TutorialStep.Movement, TutorialStep.FirstEnemies, TutorialStep.Experience, TutorialStep.FirstReward,
            TutorialStep.OrbitalPlacement, TutorialStep.SectorGoal, TutorialStep.FirstEvent, TutorialStep.Exit, TutorialStep.Completed }));
        Assert.That(TutorialController.IsActive, Is.False);
        yield return CoreTestSupport.Await(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
            !SceneTransitionOverlay.IsTransitioning);
        Assert.That(TutorialController.NeedsTutorial, Is.False);
        Assert.That(RunStateManager.Instance.CurrentSector, Is.Null, "Completing training returns to the bunker without beginning a normal run.");
        TutorialController.ResetCompletion();
        Assert.That(TutorialController.NeedsTutorial, Is.True);
        starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        BunkerContext.Instance.Panels.OpenDepthSelect(starter.transform);
        offer = Object.FindFirstObjectByType<BunkerTrialPanel>();
        Assert.That(offer, Is.Not.Null);
        ((Button)new UnityEditor.SerializedObject(offer).FindProperty("leaveButton").objectReferenceValue).onClick.Invoke();
        Assert.That(offer.IsOpen, Is.False);
        Assert.That(RunStateManager.Instance.CurrentSector, Is.Null, "Skipping must not start a run.");
        Assert.That(TutorialController.NeedsTutorial, Is.False);
        Assert.That(PlayerPrefs.GetInt(Key, 0), Is.Zero, "A skip must not be recorded as completed training.");
        // The real route and contract must follow a skip, not enter sector zero.
        yield return null;
        var graph = (RunRouteGraph)typeof(BunkerRunStarter).GetField("surfaceGraph", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(starter);
        var node = graph.Entries.OrderBy(n => n.DurationSeconds).First();
        var routeButton = GameObject.Find($"Route location {node.SectorNumber}-{node.Row + 1}").GetComponent<Button>();
        Assert.That(routeButton.IsInteractable(), Is.True);
        routeButton.onClick.Invoke();
        yield return null;
        GameObject.Find("Route confirm").GetComponent<Button>().onClick.Invoke();
        yield return null;
        var picker = Object.FindFirstObjectByType<ExpeditionTaskPicker>();
        Assert.That(picker, Is.Not.Null);
        CoreTestSupport.ChooseContract(picker);
        picker.transform.Find("TaskPanel/Launch").GetComponent<Button>().onClick.Invoke();
        yield return CoreTestSupport.Await(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MVP" &&
            ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning &&
            RunStateManager.Instance.CurrentLevel == 1 && RunFlowController.Instance.Phase == RunPhase.NormalSector);
        Assert.That(TutorialController.IsActive, Is.False);
        Assert.That(RunStateManager.Instance.CurrentSector.RouteNode, Is.SameAs(node));
    }

    private static IEnumerator Restart()
    {
        int run = RunStateManager.Instance.RunId;
        RunEndService.Instance.RestartRun(RunEndReason.ReturnedToBunker);
        yield return CoreTestSupport.Await(() => RunStateManager.Instance.RunId != run &&
            !SceneTransitionOverlay.IsTransitioning && Object.FindFirstObjectByType<CharacterSpawner>()?.SpawnedPlayer != null);
    }

    private static IEnumerator ClickCard()
    {
        var panel = Object.FindFirstObjectByType<UpgradePanelView>();
        Assert.That(panel, Is.Not.Null);
        var card = panel.GetComponentsInChildren<UpgradeCardView>().First();
        var button = card.GetComponent<Button>();
        yield return CoreTestSupport.Await(() => button.IsInteractable());
        button.onClick.Invoke();
    }

    private static IEnumerator Capture(string name)
    {
        // Camera/UI readback also works while the editor Game tab is not foreground.
        yield return null;
        if (name == "07-event") yield return new WaitForSecondsRealtime(0.5f);
        Canvas.ForceUpdateCanvases();
        var overlay = Object.FindFirstObjectByType<TutorialOverlay>();
        Assert.That(overlay, Is.Not.Null);
        Assert.That(overlay.canvasRenderer, Is.Not.Null, "Dim/frame/arrow need a real CanvasRenderer.");
        var mesh = overlay.canvasRenderer.GetMesh();
        if (name == "05-mount")
        {
            Assert.That(TutorialController.Active.Station.Rig.Editing, Is.True, "The rig owns the reserve and placement hint.");
            Assert.That(mesh == null || mesh.vertexCount == 0, Is.True, "Do not mask the grid with legacy mount highlights.");
        }
        else
            Assert.That(mesh.vertexCount, Is.GreaterThan(0), "Tutorial focus overlay must draw geometry.");
        Directory.CreateDirectory("Artifacts/GeneratedQA/Tutorial");
        ScreenCapture.CaptureScreenshot("Artifacts/GeneratedQA/Tutorial/" + name + ".png");
        yield return null;
    }
}
#endif
