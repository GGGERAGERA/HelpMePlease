using UnityEngine;

namespace Subject42.Combat.OrbitalStation
{
    public enum OrbitalInteractionMode { Idle, RewardSelection, RewardFlight, RewardSecondTarget, Relocation, CustomDrawing = 6, Construction }

    // One player-local owner. Controllers retain their domain behavior and presentation.
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class OrbitalInteractionController : MonoBehaviour
    {
        private OrbitalStationRuntime station;
        private int consumedFrame = -1;
        private int escapeFrame = -1;
        private float previousScale;
        private float ownedScale;
        private bool ownsScale;
        private bool constructorOwnsPause;
        private float constructorResumeScale = 1f;
        private bool ownsBulletTime;
        private bool bulletTimeAudioActive;
        private float bulletBaseScale, bulletScale, bulletBaseFixedStep, bulletFixedStep;
        private CharacterMovement2D movement;
        internal float BulletTimeScale => ownsBulletTime ? bulletScale / bulletBaseScale : 1f;
        public float BulletTimeBlend => ownsBulletTime ? Mathf.InverseLerp(1f, station.BulletTime.WorldTimeScale, BulletTimeScale) : 0f;
        private OrbitalInteractionMode beforeDraw;
        private float beforeDrawScale;
        public bool IsCustomDrawing => Mode == OrbitalInteractionMode.CustomDrawing || station != null && station.HasPendingCustomRings;
        public OrbitalInteractionMode Mode { get; private set; }
        public bool IsIdle => Mode == OrbitalInteractionMode.Idle;
        public bool IsConstructing => Mode == OrbitalInteractionMode.Construction;
        public bool IsChoosingReward => rewardChoosing?.Invoke() ?? false;
        private bool ConstructorBlocked => !Alive || station.IsRunEnded || !station.Owner.CanControl ||
            IsGameplayInputBlocked || (constructorModalBlocked?.Invoke() ?? false);
        public bool CanOpenConstructor => !ConstructorBlocked && station.UsesSegmentedOrbit &&
            (IsIdle && QueueIdle && station.RewardFlow.PendingReward == null && Time.timeScale > 0f ||
                Mode == OrbitalInteractionMode.RewardSelection && IsChoosingReward &&
                station.RewardFlow.IsAwaitingConstructor && Time.timeScale == 0f);
        public bool CanEditConstructor => !ConstructorBlocked && IsConstructing && Time.timeScale == 0f &&
            (constructorOwnsPause || IsChoosingReward && station.RewardFlow.IsAwaitingConstructor);
        public bool BeginConstructor()
        {
            if (!CanOpenConstructor) return false;
            if (!station.UsesTelekineticRig) station.ResetOrbitAnomaly();
            constructorOwnsPause = !IsChoosingReward;
            if (constructorOwnsPause)
            {
                ReleaseBulletTime();
                constructorResumeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            Mode = OrbitalInteractionMode.Construction;
            consumedFrame = Time.frameCount;
            return true;
        }
        public void EndConstructor()
        {
            bool ownedPause = constructorOwnsPause;
            constructorOwnsPause = false;
            if (IsConstructing) Mode = OrbitalInteractionMode.Idle;
            consumedFrame = Time.frameCount;
            if (!ownedPause || !Alive || station.IsRunEnded || SceneTransitionOverlay.IsTransitioning ||
                IsGameplayInputBlocked || IsChoosingReward) return;
            if (Time.timeScale == 0f) Time.timeScale = constructorResumeScale;
            constructorResumeScale = 1f;
            if (Time.timeScale > 0f) constructorClosed?.Invoke();
        }
        public bool TryToggleConstructor()
        {
            if (IsConstructing)
            {
                if (!CanEditConstructor) return false;
                station.Interaction.CloseConstructor();
                return true;
            }
            return CanOpenConstructor && station.Interaction.OpenConstructor();
        }
        public bool IsGameplayInputBlocked => IsCustomDrawing || SceneTransitionOverlay.IsTransitioning
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            || DebugSuppressPlayerInput || (DevelopmentInputBlocker?.Invoke() ?? false)
            || Subject42DebugMenu.HubBlocksKeyboardInput || Subject42.Visuals.LiveVisualStudio.BlocksKeyboardInput
#endif
            ;
        public bool IsGameplayPointerBlocked => IsGameplayInputBlocked
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            || Subject42DebugMenu.HubBlocksGameplayPointer || Subject42.Visuals.LiveVisualStudio.BlocksGameplayPointer
#endif
            ;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool DebugSuppressPlayerInput { get; set; }
        public System.Func<bool> DevelopmentInputBlocker { get; set; }
        public void DebugConsumeExternalUiEscape() => escapeFrame = consumedFrame = Time.frameCount;
#endif
        private bool Alive => station != null && station.IsInitialized && station.Owner != null && !station.Owner.IsDead;
        private System.Func<bool> rewardQueueIdle, rewardChoosing;
        private System.Func<bool> constructorModalBlocked;
        private System.Action constructorClosed;
        public bool IsRewardQueueIdle => rewardQueueIdle?.Invoke() ?? true;
        private bool QueueIdle => IsRewardQueueIdle;
        public void BindRewardQueue(System.Func<bool> idle, System.Func<bool> choosing,
            System.Action onConstructorClosed = null, System.Func<bool> modalBlocked = null)
        {
            rewardQueueIdle = idle; rewardChoosing = choosing;
            constructorClosed = onConstructorClosed; constructorModalBlocked = modalBlocked;
        }
        public bool CanTransition => IsIdle && QueueIdle && !IsCustomDrawing;
        public bool CanQueueDebugPlacement => IsIdle && QueueIdle;
        public bool CanUseDebugPlacement => CanQueueDebugPlacement && !IsGameplayPointerBlocked && consumedFrame != Time.frameCount;
        public bool CanStartRelocation => Alive && !station.UsesSegmentedOrbit && !IsGameplayPointerBlocked && QueueIdle &&
            !station.IsDebugPlacementActive && Time.timeScale > 0f && consumedFrame != Time.frameCount &&
            IsIdle;
        public bool CanConsumeRewardPointer => Alive && !IsGameplayPointerBlocked && consumedFrame != Time.frameCount &&
            (Mode == OrbitalInteractionMode.RewardSelection || Mode == OrbitalInteractionMode.RewardSecondTarget);
        public Camera PointerCamera { get; private set; }
        public void BindCamera(Camera camera) => PointerCamera = camera;

        public void Bind(OrbitalStationRuntime runtime)
        {
            ReleaseBulletTime();
            station = runtime;
            movement = station != null && station.Owner != null
                ? station.Owner.Transform.GetComponent<CharacterMovement2D>() : null;
            Mode = OrbitalInteractionMode.Idle;
        }

        public void TickBulletTime(bool active, BulletTimeAbility ability, float unscaledDeltaTime)
        {
            // Never overwrite another time owner (pause, rewards, transition, death or reset).
            if (!Alive || !IsIdle || !QueueIdle || IsGameplayPointerBlocked || Time.timeScale <= 0f ||
                ownsBulletTime && !Mathf.Approximately(Time.timeScale, bulletScale))
            { ReleaseBulletTime(); return; }
            if (!ownsBulletTime)
            {
                if (!active) return;
                bulletBaseScale = bulletScale = Time.timeScale;
                bulletBaseFixedStep = bulletFixedStep = Time.fixedDeltaTime;
                ownsBulletTime = true;
            }
            if (bulletTimeAudioActive != active)
            {
                bulletTimeAudioActive = active;
                AudioService.Instance?.PlayAt(active ? AudioCueId.BulletTimeEnter : AudioCueId.BulletTimeExit,
                    station.transform.position);
            }
            float scale = ability.WorldTimeScale;
            float duration = active ? ability.EnterBlendDuration : ability.ExitBlendDuration;
            float target = active ? bulletBaseScale * scale : bulletBaseScale;
            bulletScale = Mathf.MoveTowards(bulletScale, target,
                bulletBaseScale * (1f - scale) * unscaledDeltaTime / duration);
            Time.timeScale = bulletScale;
            float worldScale = bulletScale / bulletBaseScale;
            bulletFixedStep = bulletBaseFixedStep * worldScale;
            Time.fixedDeltaTime = bulletFixedStep;
            // Player locomotion still uses scaled physics time, with one relative modifier.
            float playerScale = Mathf.Lerp(1f, ability.PlayerEffectiveTimeScale,
                Mathf.InverseLerp(1f, scale, worldScale));
            if (movement != null) movement.BulletTimeControlMultiplier = playerScale / worldScale;
            if (!active && Mathf.Approximately(bulletScale, bulletBaseScale)) ReleaseBulletTime();
        }

        public void ReleaseBulletTime()
        {
            // Pause, reward selection, disable and reset release time ownership silently.
            bulletTimeAudioActive = false;
            if (!ownsBulletTime) return;
            if (Mathf.Approximately(Time.timeScale, bulletScale)) Time.timeScale = bulletBaseScale;
            if (Mathf.Approximately(Time.fixedDeltaTime, bulletFixedStep)) Time.fixedDeltaTime = bulletBaseFixedStep;
            if (movement != null) movement.BulletTimeControlMultiplier = 1f;
            ownsBulletTime = false;
            station?.BulletTime.Release();
        }
        public void PrepareForExternalPause()
        {
            if (station != null && !station.UsesTelekineticRig) station.ResetOrbitAnomaly();
            if (IsConstructing) station.Interaction.CloseConstructor();
            ReleaseBulletTime();
            station?.GetComponent<OrbitalRelocationController>()?.CancelDrag("external pause");
        }
        public bool BeginReward()
        {
            if (!Alive || Mode == OrbitalInteractionMode.RewardSelection || Mode == OrbitalInteractionMode.RewardFlight ||
                Mode == OrbitalInteractionMode.RewardSecondTarget) return false;
            station.GetComponent<OrbitalRelocationController>()?.CancelDrag("reward started");
            ReleaseBulletTime();
            Mode = OrbitalInteractionMode.RewardSelection;
            return true;
        }
        public void SetRewardPhase(OrbitalInteractionMode mode) => Mode = mode;
        public void EndReward()
        {
            if (Mode == OrbitalInteractionMode.CustomDrawing) beforeDraw = OrbitalInteractionMode.Idle;
            else Mode = OrbitalInteractionMode.Idle;
            consumedFrame = Time.frameCount;
        }
        public void BeginCustomDraw()
        {
            if (Mode == OrbitalInteractionMode.CustomDrawing) return;
            PrepareForExternalPause();
            beforeDraw = Mode;
            beforeDrawScale = Time.timeScale;
            Mode = OrbitalInteractionMode.CustomDrawing;
            Time.timeScale = 0f;
        }
        public void EndCustomDraw()
        {
            if (Mode != OrbitalInteractionMode.CustomDrawing) return;
            Mode = beforeDraw;
            consumedFrame = Time.frameCount;
            if (!SceneTransitionOverlay.IsTransitioning && station?.Owner != null && !station.Owner.IsDead)
                Time.timeScale = (rewardChoosing?.Invoke() ?? false) ? 0f : beforeDrawScale;
        }
        public bool BeginRelocation()
        {
            if (!CanStartRelocation) return false;
            ReleaseBulletTime();
            Mode = OrbitalInteractionMode.Relocation;
            previousScale = Time.timeScale;
            ownedScale = Mathf.Min(previousScale, OrbitalPresentationConfig.Active.RelocationTimeScale);
            ownsScale = ownedScale != previousScale;
            Time.timeScale = ownedScale;
            return true;
        }
        public void EndRelocation()
        {
            if (Mode != OrbitalInteractionMode.Relocation) return;
            // Do not undo another owner's pause or reward pause.
            if (ownsScale && Time.timeScale == ownedScale && QueueIdle) Time.timeScale = previousScale;
            ownsScale = false;
            Mode = OrbitalInteractionMode.Idle;
            consumedFrame = Time.frameCount;
        }
        // Pause calls this too: consumption remains true after cancellation in either Update order.
        public bool TryConsumeEscape()
        {
            if (escapeFrame == Time.frameCount) return true;
            var exchange = ProductionExplorationSectorController.ActiveInstance?.Exchange;
            if (exchange != null && exchange.IsOpen)
            {
                escapeFrame = consumedFrame = Time.frameCount;
                exchange.Cancel();
                return true;
            }
            if (IsGameplayInputBlocked) { escapeFrame = consumedFrame = Time.frameCount; return true; }
            if (IsIdle) return false;
            escapeFrame = consumedFrame = Time.frameCount;
            if (IsConstructing && station.Interaction.CancelConstructorSelection()) return true;
            CancelActive();
            return true;
        }
        private void CancelActive()
        {
            if (IsConstructing) { station.Interaction.CloseConstructor(); return; }
            station?.RewardFlow?.CancelForSceneTransition();
            station?.GetComponent<OrbitalRelocationController>()?.CancelDrag("interaction cancelled");
        }
        private void OnDisable() { ReleaseBulletTime(); if (!IsIdle) CancelActive(); }

        private void Update()
        {
            if (!Alive) { ReleaseBulletTime(); if (!IsIdle) CancelActive(); return; }
            if (IsGameplayPointerBlocked) return;
            if (Input.GetKeyDown(KeyCode.Tab)) { TryToggleConstructor(); return; }
            if (Input.GetKeyDown(KeyCode.Escape)) { TryConsumeEscape(); return; }
            if (Input.GetMouseButtonDown(1) && !IsIdle)
            { consumedFrame = Time.frameCount; CancelActive(); }
            if (Mode == OrbitalInteractionMode.Relocation && (IsGameplayInputBlocked || !QueueIdle || Time.timeScale <= 0f))
                station.GetComponent<OrbitalRelocationController>()?.CancelDrag("input blocked");
        }
    }
}
