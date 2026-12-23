#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Part = Subject42.Combat.Telekinetic.TelekineticPart;

public sealed partial class TelekineticVisualCorrectionTests
{
    [Category("Core"), UnityTest, Timeout(180000)]
    public IEnumerator HeroControlsInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        foreach (var asset in new[] { "01_Gera", "02_Di-mag", "03_Vika", "01_Gera" })
        {
            yield return CoreTestSupport.Await(() => Object.FindFirstObjectByType<BunkerPlayerLoadoutController>() is { IsReady: true }
                && !SceneTransitionOverlay.IsTransitioning);
            var character = AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/" + asset + ".asset");
            yield return ChooseSubject(character);
            // Repeat first-use hints for each subject only in the isolated profile.
            PlayerPrefs.SetInt(MetaProgressionManager.TutorialCompletionKeyPrefix + "Controls.OrbitalShift", 0);
            var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
            starter.StartRun(starter.transform);
            yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == "MVP"
                && ProductionSceneComposition.Active is { IsReady: true } && !SceneTransitionOverlay.IsTransitioning);
            yield return CoreTestSupport.SelectInitialRouteNode();
            var player = Object.FindFirstObjectByType<CharacterSpawner>();
            Assert.That(player.SpawnedCharacterData, Is.SameAs(character));
            Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
            player.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable = true;
            MoveToClearLane(player);
            yield return Frames(3);
            yield return CheckControls(player, character);
            if (character.Id == CharacterId.DiMag) yield return CheckShiftEffects(player);
            RunEndService.Instance.ReturnToBunker();
        }
        yield return CoreTestSupport.Await(() => SceneManager.GetActiveScene().name == RunEndService.BunkerSceneName &&
            !SceneTransitionOverlay.IsTransitioning);
    }

    private static void MoveToClearLane(CharacterSpawner player)
    {
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        var bounds = GameplayAreaService.Instance.PlayableArea.bounds;
        var collider = body.GetComponents<Collider2D>().First(c => c.enabled && !c.isTrigger);
        for (int y = 4; y < 16; y++)
        for (int x = 4; x < 16; x++)
        {
            var start = new Vector2(Mathf.Lerp(bounds.min.x, bounds.max.x, x / 20f), Mathf.Lerp(bounds.min.y, bounds.max.y, y / 20f));
            if (LevelAnomalyController.Instance.FindOrbitZone(start) != null ||
                Physics2D.OverlapBoxAll(start + Vector2.right * 1.5f, new Vector2(5, 3), 0)
                    .Any(c => !c.isTrigger && c.attachedRigidbody != body && collider.CanContact(c))) continue;
            body.position = start;
            body.transform.position = start;
            body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            return;
        }
        Assert.Fail("No clear lane for the Space test.");
    }

    private static IEnumerator ChooseSubject(CharacterData character)
    {
        Assert.That(PlayerPrefs.IsSandboxActive, Is.True);
        BunkerStationProgressionService.Instance.DebugSetStationLevel(BunkerStationId.Character, 3);
        var panels = Object.FindFirstObjectByType<BunkerPanelManager>();
        panels.OpenCharacterSelection();
        yield return null;
        var window = Object.FindObjectsByType<BunkerSelectionWindow>(FindObjectsSortMode.None).Single(w => w.IsOpen);
        window.GetComponentsInChildren<BunkerSelectionCardView>().Single(c => c.EntryId == character.Id.ToString())
            .GetComponent<Button>().onClick.Invoke();
        foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
        {
            LocalizationService.Instance.SetLanguage(language);
            yield return Capture($"subject-{character.Id}-{language}");
            var label = window.GetComponentsInChildren<TMP_Text>().Single(t => t.text == character.LocalizedCombatTypeDescription);
            Assert.That(label.isTextOverflowing, Is.False, label.text);
        }
        var confirm = (Button)new SerializedObject(window).FindProperty("confirmButton").objectReferenceValue;
        if (confirm.isActiveAndEnabled && confirm.interactable) confirm.onClick.Invoke();
        Assert.That(RunSelectionManager.Instance.SelectedCharacter, Is.SameAs(character));
        panels.CloseAll(false);
        yield return null;
    }

    private static IEnumerator WaitForPointer(OrbitalCenterShift center)
    {
        EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView")).Focus();
        yield return CoreTestSupport.Await(() => center.CanControl);
    }

    private static void Steer(OrbitalCenterShift center, Vector2 offset, float dt, bool held = true)
    {
        Assert.That(center.CanControl, Is.True, $"Pointer needs a focused Game View. Focus={Application.isFocused}");
        typeof(OrbitalCenterShift).GetMethod("AdvancePointer", Hidden).Invoke(center,
            new object[] { held && !center.IsPointerSteering, held, false, (Vector2)center.RangeCenter + offset, dt });
    }

    private static IEnumerator CheckControls(CharacterSpawner player, CharacterData character)
    {
        var station = player.Station;
        var rig = station.Rig;
        var movement = player.SpawnedPlayer.GetComponent<CharacterMovement2D>();
        var center = station.GetComponent<OrbitalCenterShift>();
        var range = station.GetComponentInChildren<OrbitalCenterRangeView>();
        var line = (LineRenderer)new SerializedObject(range).FindProperty("line").objectReferenceValue;
        var hint = Object.FindFirstObjectByType<ControlOnboarding>().GetComponentInChildren<TMP_Text>();
        // Onboarding follows pointer ownership in LateUpdate, including OS/Game View focus.
        yield return WaitForPointer(center);
        yield return Frames(2);
        foreach (var language in new[] { GameLanguage.Russian, GameLanguage.English })
        {
            LocalizationService.Instance.SetLanguage(language);
            yield return null;
            Assert.That(hint.text, Is.EqualTo(LocalizationService.Instance.Get(character.controlsHintKey)));
            Assert.That(hint.enabled, Is.True);
            yield return Capture($"controls-{character.Id}-{language}");
            var corners = new Vector3[4];
            hint.rectTransform.GetWorldCorners(corners);
            Assert.That(corners[0].x, Is.GreaterThan(Screen.width * .65f));
            Assert.That(corners[2].y, Is.LessThan(Screen.height * .25f));
            Assert.That(hint.isTextOverflowing, Is.False, hint.text);
        }

        Assert.That(rig.Build.Items.Single().Kind, Is.EqualTo(Part.Pistol));
        Assert.That(rig.AutoRotate, Is.True);
        Assert.That(rig.RotationEnergy, Is.EqualTo(100));
        Assert.That(station.BulletTime.Energy, Is.EqualTo(1));
        station.enabled = false; // Step the actual rig and pointer independently of OS polling.
        var filter = movement.DirectionalInputFilter;
        movement.DirectionalInputFilter = null;
        float start = rig.Angle;
        rig.AdvanceRotation(1, true, false);
        Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.EqualTo(90).Within(.001));
        rig.AdvanceRotation(1, false, true);
        Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.Zero.Within(.001));
        Assert.That(rig.RotationEnergy, Is.EqualTo(50));
        rig.AdvanceRotation(2.2f, true, false);
        Assert.That(rig.RotationEnergy, Is.Zero);
        float stopped = rig.Angle;
        int shots = rig.ShotsFired;
        for (int i = 0; i < 60; i++) rig.Tick(1f / 60, true, false, true);
        Assert.That(rig.ShotsFired, Is.GreaterThan(shots));
        Assert.That(rig.Angle, Is.EqualTo(stopped));
        float rate = character.Id == CharacterId.Gera ? 18 : 12;
        rig.AdvanceRotation(1, false, false);
        Assert.That(rig.RotationEnergy, Is.EqualTo(rate));
        Assert.That(Mathf.DeltaAngle(stopped, rig.Angle), Is.EqualTo(12).Within(.001));
        rig.AdvanceRotation(100 / rate - 1, false, false);
        Assert.That(rig.RotationEnergy, Is.EqualTo(100).Within(.001));

        float limit = character.Id == CharacterId.Vika ? 5 : 4;
        float walking = movement.WalkingSpeed;
        Steer(center, Vector2.right * 10, .25f);
        Assert.That(center.Offset.x, Is.EqualTo(1.5f).Within(.001));
        Steer(center, Vector2.right * 10, 1);
        yield return new WaitForSecondsRealtime(.5f);
        Assert.That(hint.enabled, Is.False, "The hint must fade out after the first shift.");
        if (character.Id == CharacterId.Vika) yield return CheckMarkerCorners(center.RangeCenter);
        yield return Capture("range-" + character.Id);
        Assert.That(center.Offset.magnitude, Is.EqualTo(limit).Within(.001));
        Assert.That(line.enabled, Is.True);
        Assert.That(Vector2.Distance(line.GetPosition(0), center.RangeCenter), Is.EqualTo(limit).Within(.01));
        Assert.That(movement.WalkingSpeed, Is.EqualTo(.7f * walking).Within(.001));
        Steer(center, Vector2.zero, .25f, false);
        Assert.That(center.Offset.magnitude, Is.EqualTo(limit - 2).Within(.001));
        Steer(center, Vector2.zero, .5f, false);
        Assert.That(center.Offset, Is.EqualTo(Vector2.zero));
        Assert.That(movement.WalkingSpeed, Is.EqualTo(walking).Within(.001));

        station.BulletTime.Tick(true, .3f);
        station.InputOwner.TickBulletTime(true, station.BulletTime, .3f);
        Assert.That(Time.timeScale, Is.EqualTo(.4f).Within(.001));
        Assert.That(movement.BulletTimeControlMultiplier, Is.EqualTo(1.875f).Within(.001));
        var gun = rig.Build.Items.Single();
        gun.ShotRemaining = 1;
        start = rig.Angle;
        float seconds = rig.CombatSeconds;
        rig.Tick(.4f, true, false, true);
        float turn = character.Id == CharacterId.DiMag ? 90 : 36;
        Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.EqualTo(turn).Within(.001));
        Assert.That(rig.RotationEnergy, Is.EqualTo(100 - turn * 25 / 90).Within(.001));
        Assert.That(gun.ShotRemaining, Is.EqualTo(.6f).Within(.001));
        Assert.That(rig.CombatSeconds - seconds, Is.EqualTo(.4f).Within(.001));
        start = rig.Angle;
        rig.AdvanceRotation(.4f, false, false);
        Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.EqualTo(turn * 12 / 90).Within(.001));
        Assert.That(rig.RotationEnergy, Is.EqualTo(100 - turn * 25 / 90 + rate * .4f).Within(.001));
        Debug.Log($"[Demo4] {character.Id} recovery={rate}/s, range={limit}, Shift={turn} deg/s, walk={walking}");

        if (character.Id == CharacterId.DiMag)
        {
            var zones = LevelAnomalyController.Instance;
            var data = AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset");
            var stasis = zones.SpawnSiteZone(data, center.RangeCenter, Vector2.one * 2);
            start = rig.Angle;
            rig.Tick(.2f, true, false, true);
            Assert.That(rig.ActiveAnomaly, Is.EqualTo(LocalAnomalyType.Stasis));
            Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.EqualTo(22.5f).Within(.001));
            zones.CollapseSiteZone(stasis);
            rig.ResetAnomaly();
        }

        Steer(center, Vector2.up * 3, .2f);
        Assert.That(movement.DashKey, Is.EqualTo(KeyCode.Space));
        typeof(CharacterMovement2D).GetMethod("TryStartDash", Hidden).Invoke(movement, null);
        Assert.That(movement.IsDashReady, Is.False);
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        float energy = rig.RotationEnergy, slow = station.BulletTime.Energy, cooldown = movement.DashCooldownRemaining;
        start = rig.Angle;
        seconds = rig.CombatSeconds;
        var offset = center.Offset;
        station.enabled = true;
        movement.DirectionalInputFilter = filter;
        yield return Frames(8);
        Assert.That(Time.timeScale, Is.Zero);
        Assert.That(rig.CombatSeconds, Is.EqualTo(seconds));
        Assert.That(rig.Angle, Is.EqualTo(start));
        Assert.That(rig.RotationEnergy, Is.EqualTo(energy));
        Assert.That(station.BulletTime.Energy, Is.EqualTo(slow));
        Assert.That(movement.DashCooldownRemaining, Is.EqualTo(cooldown));
        Assert.That(center.Offset, Is.EqualTo(offset));
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        Assert.That(Time.timeScale, Is.EqualTo(1).Within(.001));
        var origin = center.RangeCenter;
        yield return CoreTestSupport.Await(() => rig.CombatSeconds >= seconds + .4f);
        Assert.That(Vector2.Distance(origin, center.RangeCenter), Is.GreaterThan(1),
            $"Dash from {origin} to {center.RangeCenter} in {rig.CombatSeconds - seconds}s, cooldown {movement.DashCooldownRemaining}");
        Assert.That(center.Offset, Is.EqualTo(Vector2.zero));
        // Check the production Update loop as Shift blends in and out, including the first frame.
        MoveToClearLane(player);
        yield return Frames(3);
        float real = Time.unscaledTime;
        seconds = rig.CombatSeconds;
        start = rig.Angle;
        station.DebugBulletTimeHeld = true;
        yield return CoreTestSupport.Await(() => Time.unscaledTime >= real + .55f);
        Assert.That(Time.timeScale, Is.EqualTo(.4f).Within(.001));
        station.DebugBulletTimeHeld = false;
        yield return CoreTestSupport.Await(() => Time.timeScale >= .999f);
        float elapsed = character.Id == CharacterId.DiMag ? Time.unscaledTime - real : rig.CombatSeconds - seconds;
        Assert.That(Mathf.DeltaAngle(start, rig.Angle), Is.EqualTo(12 * elapsed).Within(.03f), character.name);
    }

    private static IEnumerator CheckMarkerCorners(Vector3 origin)
    {
        var hud = HUDManager.Instance;
        var target = new GameObject("Relay marker test").transform;
        var marker = hud.CreateWorldEventMarker(target, "event.relay.marker");
        var corners = new Vector3[4];
        foreach (int side in new[] { -1, 1 })
        {
            target.position = origin + new Vector3(side * 40, 35, 0);
            yield return Capture(side < 0 ? "marker-left" : "marker-right");
            var panel = side < 0 ? (RectTransform)Object.FindFirstObjectByType<ConstructorHudHint>().transform
                : Object.FindFirstObjectByType<TacticalMapHUD>().LayoutRoot;
            panel.GetWorldCorners(corners);
            Assert.That(marker.isActiveAndEnabled, Is.True);
            Assert.That(marker.transform.position.y, Is.LessThan(corners[0].y - 10));
        }
        target.position = origin + new Vector3(-40, -35, 0);
        yield return Capture("marker-bottom-left");
        var tracker = Object.FindFirstObjectByType<GameplayTargetTracker>().LayoutRoot;
        Assert.That(tracker.gameObject.activeInHierarchy, Is.True);
        tracker.GetWorldCorners(corners);
        float trackerTop = corners[2].y;
        marker.GetComponentInChildren<TMP_Text>().rectTransform.GetWorldCorners(corners);
        Assert.That(corners[0].y, Is.GreaterThan(trackerTop), "Relay label overlaps nearest target");
        hud.RemoveWorldEventMarker(marker);
        Object.Destroy(target.gameObject);
    }

    private static IEnumerator CheckShiftEffects(CharacterSpawner player)
    {
        var station = player.Station;
        MoveToClearLane(player);
        var rig = station.Rig;
        station.enabled = false;
        ((ProductionOrbitalCombatAdapter)station.Combat).DebugClearProjectiles();
        var target = WeaponTarget();
        yield return null;
        var setup = new ModuleScenario(station, new[] { target });
        setup.Equip((Part.Link, 1, 0, 1), (Part.Pistol, 1, 1, 0), (Part.Pistol, 1, -1, 0), (Part.Echo, -1, 1, 0));
        var gun = rig.Build.At(Vector2Int.one);
        station.State.TelekineticAngle = -gun.Heading;
        gun.ShotRemaining = 0;
        target.SetRuntimeMaxHealth(100);
        AlignEnemy(target, (Vector2)rig.Construction.position + Vector2.right * 4.4f);
        station.BulletTime.Tick(true, .3f);
        station.InputOwner.TickBulletTime(true, station.BulletTime, .3f);
        rig.Tick(.08f, false, false, true);
        Assert.That(target.CurrentHealth, Is.EqualTo(100), "A bullet must not take Di-mag's rotation clock.");
        rig.Tick(.17f, false, false, true);
        Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
        gun.ShotRemaining = 60;
        int echoes = rig.EchoShots;
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        station.enabled = true;
        float resumeAt = Time.unscaledTime + 2.1f;
        yield return CoreTestSupport.Await(() => Time.unscaledTime >= resumeAt);
        Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
        Assert.That(rig.EchoShots, Is.EqualTo(echoes));
        station.enabled = false;
        Assert.That(station.InputOwner.TryToggleConstructor(), Is.True);
        station.InputOwner.TickBulletTime(true, station.BulletTime, .3f);
        rig.Tick(1.7f, false, false, true);
        Assert.That(rig.ActiveLinkMarks, Is.EqualTo(1));
        Assert.That(rig.EchoShots, Is.EqualTo(echoes));
        rig.Tick(.35f, false, false, true);
        Assert.That(rig.ActiveLinkMarks, Is.Zero);
        Assert.That(rig.EchoShots, Is.EqualTo(echoes + 1));
        station.InputOwner.ReleaseBulletTime();
        station.enabled = true;
    }

    [Category("Core"), UnityTest, Timeout(90000)]
    public IEnumerator ShiftedRelayInMvp()
    {
        OpenStartScreen();
        yield return new EnterPlayMode();
        yield return RunWeaponScenario(CheckRelay);
    }

    private static IEnumerator CheckRelay(CharacterSpawner player)
    {
        var station = player.Station;
        var rig = station.Rig;
        var body = player.SpawnedPlayer.GetComponent<Rigidbody2D>();
        var center = station.GetComponent<OrbitalCenterShift>();
        var spawner = Object.FindFirstObjectByType<WorldEventSpawner>();
        spawner.ConfigureDebugConcurrentEventCapacity(16);
        var prefab = spawner.EventPrefabs.OfType<OrbitalRelayEvent>().Single();
        Assert.That(spawner.SpawnDebugEventAt(prefab, body.position, false, out var spawned), Is.True);
        var relay = (OrbitalRelayEvent)spawned;
        yield return CoreTestSupport.Await(() => relay.CanInteract);
        relay.Interact();
        Assert.That(relay.ActiveNode.TryGetContactCircle(out var node, out var radius), Is.True);
        station.enabled = false;
        var movement = body.GetComponent<CharacterMovement2D>();
        var filter = movement.DirectionalInputFilter;
        movement.DirectionalInputFilter = null;
        Vector2 outward = (node - (Vector2)relay.transform.position).normalized;
        float heading = Vector2.SignedAngle(Vector2.right, outward);
        void Position(float distance)
        {
            body.position = node - outward * distance;
            body.transform.position = body.position;
            Physics2D.SyncTransforms();
            center.Refresh();
        }
        var setup = new ModuleScenario(station, new EnemyHealth[0]);
        setup.Equip((Part.Pistol, 1, 0, 0), (Part.FR, -1, 0, 0));
        station.State.TelekineticAngle = heading;
        rig.Tick(0, false, false, false);
        foreach (float distance in new[] { 0f, -rig.CellSpacing, -2 * rig.CellSpacing })
        {
            Position(distance);
            yield return Frames(3);
            Assert.That(relay.IsPlayerInside, Is.True);
            Assert.That(rig.HasBodyContact(node, radius), Is.False);
            Assert.That(relay.Snapshot.ContactProgress, Is.Zero, "Hero, FR and empty cell cannot charge Relay.");
        }
        Position(4);
        var gun = rig.Build.At(Vector2Int.right);
        gun.ShotRemaining = 0;
        int shots = gun.Shots;
        rig.Tick((4 - rig.CellSpacing - .3f) / rig.Pistol.ProjectileSpeed, false, false, true);
        Assert.That(gun.Shots, Is.EqualTo(shots + 1));
        Assert.That(((ProductionOrbitalCombatAdapter)station.Combat).LabActiveProjectileCount, Is.Positive);
        yield return Frames(40);
        Assert.That(relay.Snapshot.ContactProgress, Is.Zero);
        Assert.That(relay.Snapshot.StabilizationActivations, Is.Zero);

        Position(rig.CellSpacing);
        Assert.That(rig.HasBodyContact(node, radius), Is.True, "The GUN body itself reaches the node.");
        yield return CoreTestSupport.Await(() => relay.Snapshot.ContactProgress > 0);
        Position(4);
        yield return CoreTestSupport.Await(() => relay.Snapshot.ContactProgress == 0);
        Assert.That(relay.Snapshot.StabilizationActivations, Is.Zero);

        setup.Equip((Part.Saw, 1, 0, 0));
        var blade = rig.Build.Items.Single();
        station.State.TelekineticAngle = heading - blade.Heading;
        rig.Tick(0, false, false, true);
        float arm = blade.Center.magnitude * rig.CellSpacing;
        Position(arm + 4.5f + radius + rig.Saw.ContactRadius + .04f);
        Steer(center, outward * 4.5f, 1);
        // The spinning square texture must never activate the node with its transparent corners.
        for (int i = 0; i < 12; i++)
        {
            rig.Tick(1f / 60, false, false, true);
            Assert.That(rig.HasBodyContact(node, radius), Is.False, "The base disk ends 4 cm short.");
        }
        Assert.That(station.State.TryUpgradeCategory(OrbitalRewardKind.ContactSize), Is.True);
        for (int i = 0; i < 12; i++)
        {
            rig.Tick(1f / 60, false, false, true);
            Assert.That(rig.HasBodyContact(node, radius), Is.True, "The larger disk now reaches the node.");
        }
        yield return Capture("relay-saw");
        yield return CoreTestSupport.Await(() => relay.Snapshot.StabilizationActivations == 1);
        movement.DirectionalInputFilter = filter;
        station.enabled = true;
    }
}
#endif
