using Random = GameplayRandom.RewardRandom;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;

[RequireComponent(typeof(UpgradeApplier))]
public sealed partial class UpgradeManager : MonoBehaviour
{
    private sealed class UpgradeChoiceRequest
    {
        public bool RingOfferEvaluated;
        public bool OfferNewRing;
        public readonly int PlayerLevel;
        public readonly bool IsLevelUp;
        public readonly int ChoiceCount;
        public readonly bool GuaranteeBehavior;
        public readonly bool NumericOnly;
        public readonly bool IsChestReward;
        public readonly System.Action OnClosed;

        public UpgradeChoiceRequest(
            int playerLevel,
            bool isLevelUp,
            int choiceCount,
            bool guaranteeBehavior,
            bool isChestReward,
            System.Action onClosed = null,
            bool numericOnly = false
        )
        {
            PlayerLevel = playerLevel;
            IsLevelUp = isLevelUp;
            ChoiceCount = choiceCount;
            GuaranteeBehavior = guaranteeBehavior;
            NumericOnly = numericOnly;
            IsChestReward = isChestReward;
            OnClosed = onClosed;
        }
    }

    public static UpgradeManager Instance { get; private set; }
    public event System.Action<UpgradePanelView> RewardOpened;
    public event System.Action<UpgradeData> RewardChosen;
    public event System.Action<UpgradeData> RewardCommitted;

    [Header("UI")]
    [SerializeField] private UpgradePanelView upgradePanelView;
    [SerializeField] private PauseMenuUI pauseMenu;
    [SerializeField] private LevelChoiceManager levelChoices;

    [Header("Logic")]
    [SerializeField] private UpgradeApplier upgradeApplier;
    [SerializeField] private UpgradeData[] allUpgrades;
    [SerializeField] private int choicesCount = 3;

    private readonly Queue<UpgradeChoiceRequest> pendingChoices = new();
    // GDD 11.6. Waiting for the next XP pick is not a modal state: TAB, movement,
    // loot and the exit remain usable. Only sector completion waits for the bank.
    private readonly Queue<UpgradeChoiceRequest> earnedLevels = new();
    private const float CombatGap = 5f;
    private float nextLevelChoice;
    internal bool HasEarnedLevels => earnedLevels.Count != 0;
    internal bool WithinChoiceGap => Time.time < nextLevelChoice;
    private readonly Queue<System.Action> idleCallbacks = new();
    private OrbitalRewardProvider orbitalRewardProvider;
    private OrbitalRewardFlowController orbitalRewardFlow;
    private OrbitalStationRuntime orbitalStation;
    private OrbitalInteractionController boundOrbitalInput;
    private List<UpgradeData> currentChoices;
    private bool shuttingDown;
    public bool CanAcceptWorldEventReward => !shuttingDown && upgradePanelView != null &&
        orbitalRewardProvider != null && orbitalStation != null && orbitalStation.IsInitialized;
    private bool isChoosingUpgrade;
    private bool reelPending;
    private float previousTimeScale = 1f;
    private System.Action currentOnClosed;
    private UpgradeChoiceRequest currentRequest;
    private bool hasCurrentRequest;
    private bool levelUpAudioAnnounced;
    private System.Action<UpgradeData> directRewardCommitted;
    private System.Action<UpgradeData> selectRouteReward;

    public float TimeScaleAfterRewards => previousTimeScale;

    public void BindOrbitalStation(OrbitalStationRuntime station)
    {
        UnbindOrbitalCapabilities();
        orbitalStation = station;
        if (station == null || !station.IsInitialized || !isActiveAndEnabled) return;
        boundOrbitalInput = station.InputOwner;
        boundOrbitalInput.BindRewardQueue(() => IsRewardQueueIdle, () => IsChoosingUpgrade,
            ResumeAfterConstructor, () => WorldLootRewardReel.IsActive ||
                pauseMenu != null && pauseMenu.IsPaused || levelChoices != null && levelChoices.IsChoosing);
        station.Interaction.BindRewardPanel(upgradePanelView);
        station.CustomDrawingCompleted += ResumeAfterCustomDrawing;
    }

    private void UnbindOrbitalCapabilities()
    {
        if (orbitalStation != null) orbitalStation.Interaction?.BindRewardPanel(null);
        boundOrbitalInput?.BindRewardQueue(null, null);
        boundOrbitalInput = null;
        if (orbitalStation != null) orbitalStation.CustomDrawingCompleted -= ResumeAfterCustomDrawing;
    }

    private bool ConstructorOpen => boundOrbitalInput != null && boundOrbitalInput.IsConstructing;
    public bool IsRewardQueueIdle => !ConstructorOpen && !isChoosingUpgrade && !hasCurrentRequest && !reelPending &&
        pendingChoices.Count == 0 && !CustomDrawingPending;
    private bool CustomDrawingPending => orbitalStation != null && orbitalStation.HasPendingCustomRings;

    public bool IsChoosingUpgrade => isChoosingUpgrade;

    internal bool TryOpeningPart(TelekineticBuild build, bool weapon)
    {
        if (!CanAcceptWorldEventReward || !IsRewardQueueIdle) return false;
        int guns = 0;
        foreach (var part in build.Items.Concat(build.Reserve))
        {
            if (weapon && part.IsWeapon && (part.Level > 1 || ++guns >= 2)) return true;
            if (!weapon && part.IsModule) return true;
        }
        return TryShowPartChoices(weapon, weapon ? "reward.opening.weapon" : "reward.opening.module");
    }

    private bool TryShowPartChoices(bool weapon, string title)
    {
        var partCards = orbitalRewardProvider?.BuildRoutePartChoices(upgradePanelView.CardViews.Count, weapon);
        if (partCards == null || partCards.Count == 0) return false;
        orbitalStation?.InputOwner?.PrepareForExternalPause();
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        isChoosingUpgrade = true;
        currentChoices = partCards;
        currentOnClosed = () => currentChoices = null;
        // Use the ordinary reward flow, including its eligibility and commit guard.
        upgradePanelView.Show(title, "reward.panel.chooseUpgrade", partCards, SelectUpgrade);
        RewardOpened?.Invoke(upgradePanelView);
        return true;
    }

    internal bool TryShowRouteReward(TelekineticBuild build, RewardProfile profile,
        System.Action<TelekineticItem> onSelected)
    {
        if (shuttingDown || upgradePanelView == null || !IsRewardQueueIdle)
            return false;

        bool weapon = profile == RewardProfile.WeaponLevel;
        if (build.HasPermanentField) return TryShowPartChoices(weapon, "reward.route.title");

        var targets = build.RouteRewardTargets(weapon).Take(upgradePanelView.CardViews.Count).ToList();
        if (targets.Count == 0) targets.Add(null);
        var cards = new List<UpgradeData>(targets.Count);
        foreach (var target in targets)
        {
            var part = target?.Kind ?? (weapon ? TelekineticPart.Pistol : TelekineticPart.DMG);
            int rank = target?.Level ?? 1;
            var card = ScriptableObject.CreateInstance<TelekineticRankRewardData>();
            card.hideFlags = HideFlags.HideAndDontSave;
            card.upgradeName = TelekineticBuild.DisplayNameKey(part);
            card.Part = part;
            card.RankChange = target == null ? "II" : $"{TelekineticBuild.Roman(rank)} → {TelekineticBuild.Roman(rank + 1)}";
            if (target != null && !build.Reserve.Contains(target))
                card.InstalledAt = target.Position;
            cards.Add(card);
        }

        orbitalStation?.InputOwner?.PrepareForExternalPause();
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        isChoosingUpgrade = true;
        currentChoices = cards;
        currentOnClosed = () =>
        {
            selectRouteReward = null;
            currentChoices = null;
            foreach (var card in cards) Destroy(card);
        };
        selectRouteReward = card =>
        {
            AudioService.Instance?.Play(AudioCueId.RewardSelect);
            onSelected(targets[cards.IndexOf(card)]);
            CloseUpgradeSelection();
        };
        upgradePanelView.Show("reward.route.title", "reward.panel.chooseUpgrade", cards, SelectUpgrade);
        RewardOpened?.Invoke(upgradePanelView);
        return true;
    }

    public IReadOnlyList<UpgradeData> GetEligibleNormalRewards() =>
        orbitalRewardProvider?.GetEligibleNormalRewards() ??
        System.Array.Empty<UpgradeData>();

    public bool TryBeginDirectNormalReward(
        UpgradeData reward,
        System.Action<UpgradeData> onCommitted)
        => reward is OrbitalRewardData normal && orbitalRewardProvider != null &&
            orbitalRewardProvider.GetEligibleNormalRewards().Contains(normal) &&
            TryBeginDirectReward(normal, onCommitted);

    private bool TryBeginDirectReward(
        OrbitalRewardData reward, System.Action<UpgradeData> onCommitted)
    {
        if (reward == null || shuttingDown || isChoosingUpgrade || ConstructorOpen ||
            (pendingChoices.Count > 0 && !reelPending) || CustomDrawingPending ||
            orbitalRewardProvider == null ||
            reward.PresentationOwner != orbitalRewardProvider ||
            !orbitalRewardProvider.IsEligible(reward.RewardKind))
        {
            return false;
        }

        orbitalStation?.InputOwner?.PrepareForExternalPause();
        isChoosingUpgrade = true;
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        hasCurrentRequest = false;
        currentRequest = null;
        currentOnClosed = null;
        currentChoices = new List<UpgradeData> { reward };
        bool committedSynchronously = false;
        directRewardCommitted = granted =>
        {
            committedSynchronously = true;
            onCommitted?.Invoke(granted);
        };
        SelectUpgrade(reward);
        return committedSynchronously || isChoosingUpgrade;
    }

    public void RunWhenRewardQueueIsIdle(System.Action callback)
    {
        if (callback == null)
            return;
        if (isChoosingUpgrade || ConstructorOpen || reelPending || pendingChoices.Count > 0 || CustomDrawingPending)
        {
            idleCallbacks.Enqueue(callback);
            return;
        }
        callback();
    }

    public void RequestNormalRewardReel(Vector3 position,
        System.Action<UpgradeData> onAccepted, System.Action<UpgradeData> onCommitted)
    {
        RunWhenRewardQueueIsIdle(() =>
        {
            reelPending = true;
            previousTimeScale = Time.timeScale;
            if (shuttingDown || !WorldLootRewardReel.TryShow(GetEligibleNormalRewards(), position,
                    reward => TryBeginDirectNormalReward(reward, onCommitted), onAccepted,
                    CompleteReelPresentation))
            {
                WorldLootRewardReel.ReleaseOpeningReservation();
                CompleteReelPresentation();
                Debug.LogWarning("[UpgradeManager] No eligible reel reward or reel view unavailable; no substitute granted.");
            }
        });
    }

    private void CompleteReelPresentation()
    {
        reelPending = false;
        ResumeAfterCustomDrawing();
    }

    // BeginNewRun has no scene gateway instance yet. Publish only a fully valid grant.
    public static bool TryGrantPendingCasinoBonus(OrbitalRunState state,
        OrbitalSlotSymbol bonus, out OrbitalRunState granted)
    {
        granted = null;
        if (state == null || !state.Validate(out _)) return false;
        if (state.Telekinetic?.HasPermanentField == true && OrbitalSlotMachine.IsWaitingForWeaponUnlock(bonus)) return false;
        var candidate = JsonUtility.FromJson<OrbitalRunState>(JsonUtility.ToJson(state));
        // JsonUtility materializes inline objects even for an uninitialized rig.
        if (!state.UsesTelekineticRig) candidate.Telekinetic = null;
        candidate.EnableTelekineticRig();
        var build = candidate.Telekinetic;
        if (bonus == OrbitalSlotSymbol.Expansion)
        {
            if (!build.Expand()) return false;
        }
        else
        {
            if (OrbitalSlotMachine.Part(bonus) is not TelekineticPart part) return false;
            build.Grant(part);
            if (bonus == OrbitalSlotSymbol.FireRatePair) build.Grant(part);
        }
        candidate.Revision++;
        if (!candidate.Validate(out _)) return false;
        granted = candidate;
        return true;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public event System.Action<UpgradeData> DebugRewardCommitted;
    public object DebugCurrentRewardRequest => hasCurrentRequest ? currentRequest : null;
    public void DebugSetRewardResumeScale(float value) => previousTimeScale = value;
    public IReadOnlyList<UpgradeData> AllUpgrades => allUpgrades;

    public void ConfigureDebugUpgradePool(
        UpgradeData[] upgrades,
        UpgradeApplier applier)
    {
        allUpgrades = upgrades ?? System.Array.Empty<UpgradeData>();
        upgradeApplier = applier != null ? applier : GetComponent<UpgradeApplier>();
        orbitalRewardProvider?.Dispose();
        orbitalRewardProvider = new OrbitalRewardProvider(allUpgrades);
    }

    public bool TryApplyDebugUpgrade(
        UpgradeData upgrade,
        out ItemGrantResult grantResult)
    {
        return TryGrantUpgrade(upgrade, out grantResult);
    }

    public int GetEligibleProductionUpgradeCount(int playerLevel)
    {
        return orbitalRewardProvider?.GetEligibleKinds().Count ?? 0;
    }

    public int GetStationAvailableProductionUpgradeCount()
    {
        if (allUpgrades == null)
            return 0;

        int count = 0;
        for (int i = 0; i < allUpgrades.Length; i++)
        {
            UpgradeData upgrade = allUpgrades[i];
            if (upgrade != null &&
                UnlockProgressService.IsUnlockedNow(upgrade.unlockData))
            {
                count++;
            }
        }

        return count;
    }

    public string GetOrbitalEligibilitySummary() =>
        orbitalRewardProvider?.GetEligibilitySummary() ?? "provider unavailable";

    public bool DebugForceOrbitalReward(OrbitalRewardKind kind)
    {
        if (shuttingDown || isChoosingUpgrade || ConstructorOpen || orbitalRewardProvider == null ||
            !orbitalRewardProvider.IsEligible(kind))
            return false;
        OrbitalRewardData reward = orbitalRewardProvider.GetDefinition(kind);
        if (reward == null)
            return false;
        int level = ExperienceManager.Instance?.CurrentLevel ?? 1;
        UpgradeChoiceRequest request = new(level, false, 1, false, false);
        BeginChoiceRequest(request, new List<UpgradeData> { reward });
        return true;
    }

    public IReadOnlyList<UpgradeData> DebugCurrentChoices => currentChoices;

    public bool DebugSelectCurrentChoice(int index)
    {
        if (!isChoosingUpgrade || currentChoices == null || index < 0 ||
            index >= currentChoices.Count)
            return false;
        SelectUpgrade(currentChoices[index]);
        return true;
    }
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (upgradeApplier == null)
            upgradeApplier = GetComponent<UpgradeApplier>();

        orbitalRewardProvider = new OrbitalRewardProvider(allUpgrades);

        if (upgradePanelView != null)
            upgradePanelView.Hide();
    }

    private void OnEnable()
    {
        shuttingDown = false;
        BindOrbitalStation(orbitalStation);
        RunStateManager.EnsureExists().RegisterSceneCleanup(ReleaseRunScene, RunSceneCleanupPhase.Rewards);
    }

    private void OnDisable()
    {
        RunStateManager.Instance?.UnregisterSceneCleanup(ReleaseRunScene);
        CancelPendingRewards();
        UnbindOrbitalCapabilities();
    }

    private void ReleaseRunScene()
    {
        shuttingDown = true;
        WorldLootRewardReel.CancelForSceneExit();
        try { CancelPendingRewards(); }
        finally
        {
            pendingChoices.Clear();
            idleCallbacks.Clear();
            currentRequest = null;
            currentOnClosed = null;
            directRewardCommitted = null;
            currentChoices = null;
            isChoosingUpgrade = hasCurrentRequest = reelPending = false;
            orbitalRewardFlow = null;
            BindOrbitalStation(null);
        }
    }

    // Terminal cancellation happens before run replacement/UI destruction, not
    // in whichever scene component happens to receive OnDisable first.
    public void CancelPendingRewards()
    {
        shuttingDown = true;
        earnedLevels.Clear();
        nextLevelChoice = 0f;
        reelPending = false;
        if (!IsChoosingUpgrade)
        {
            currentChoices = null;
            directRewardCommitted = null;
            while (pendingChoices.Count > 0)
                pendingChoices.Dequeue().OnClosed?.Invoke();
            idleCallbacks.Clear();
            return;
        }

        if (orbitalRewardFlow != null)
            orbitalRewardFlow.CancelForSceneTransition();
        isChoosingUpgrade = false;
        hasCurrentRequest = false;
        currentChoices = null;
        if (upgradePanelView != null)
            upgradePanelView.Hide();

        System.Action onClosed = currentOnClosed;
        currentOnClosed = null;
        onClosed?.Invoke();

        while (pendingChoices.Count > 0)
            pendingChoices.Dequeue().OnClosed?.Invoke();

        idleCallbacks.Clear();

        RestoreRewardTimeScale();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        orbitalRewardProvider?.Dispose();
    }

    public void ShowUpgradeChoices()
    {
        int playerLevel = ExperienceManager.Instance != null
            ? ExperienceManager.Instance.currentLevel
            : 1;

        RequestUpgradeChoices(
            new UpgradeChoiceRequest(
                playerLevel,
                isLevelUp: false,
                choicesCount,
                guaranteeBehavior: false,
                isChestReward: false
            )
        );
    }

    internal void GrantSpecialAnomaly(AnomalyPowerType? power)
    {
        if (shuttingDown) return;
        // A qualified Relay can have its own card and constructor still open.
        // Resolve the site's separate reward before the route reward is built.
        RunWhenRewardQueueIsIdle(() =>
        {
            var run = RunStateManager.Instance;
            if (shuttingDown || run == null || run.IsRunEnded) return;
            if (run.OrbitalStationState?.UsesTelekineticRig != true)
            {
                // Legacy ring lab.
                var ring = orbitalRewardProvider?.GetDefinition(OrbitalRewardKind.NewRing);
                if (!TryBeginDirectReward(ring, _ => RunMessageService.Instance?.ShowCustom(
                        "reward.panel.special", "reward.panel.newRing", 2f))) ShowUpgradeChoices();
                return;
            }

            var result = run.TryGrantAnomalyItem(power.HasValue ? AnomalyItemCatalog.Find(power.Value) : null);
            if (result is AnomalyGrantResult.Accepted or AnomalyGrantResult.Upgraded)
                RunMessageService.Instance?.ShowCustom("site.powerGranted", "site.effect." + power, 3f);
            else if (result == AnomalyGrantResult.Maxed)
                ShowUpgradeChoices();
            else
                Debug.LogError($"[UpgradeManager] Special site {power} could not pay its reward ({result}).");
        });
    }

    private void LateUpdate()
    {
        if (!HasEarnedLevels || !IsRewardQueueIdle || shuttingDown ||
            Time.timeScale <= 0f || SceneTransitionOverlay.IsTransitioning) return;
        var flow = RunFlowController.Instance;
        if (flow == null || flow.Phase == RunPhase.Stopped || flow.Phase == RunPhase.Victory) return;
        if (flow.Phase == RunPhase.NormalSector && WithinChoiceGap) return;
        RequestUpgradeChoices(earnedLevels.Dequeue());
    }

    public void ShowLevelUpChoices(int playerLevel)
    {
        UpgradeChoiceRequest request = new(
                playerLevel,
                isLevelUp: true,
                choicesCount,
                guaranteeBehavior: false,
                isChestReward: false
            );
        var run = RunStateManager.Instance;
        if (run != null && !run.IsDevelopmentRun && !run.IsFiringRange && !TutorialController.IsTutorialSector &&
            RunFlowController.Instance?.Phase == RunPhase.NormalSector &&
            (HasEarnedLevels || isChoosingUpgrade || WithinChoiceGap))
        {
            earnedLevels.Enqueue(request);
            return;
        }
        orbitalStation?.InputOwner?.PrepareForExternalPause();
        RequestUpgradeChoices(request);
    }

    public void ShowChestRewardChoices(
        int choiceCount,
        bool guaranteeBehavior,
        System.Action onClosed
    )
    {
        int playerLevel = ExperienceManager.Instance != null
            ? ExperienceManager.Instance.currentLevel
            : 1;

        RequestUpgradeChoices(
            new UpgradeChoiceRequest(
                playerLevel,
                isLevelUp: false,
                choiceCount,
                guaranteeBehavior,
                isChestReward: true,
                onClosed
            )
        );
    }

    public void ShowNumericChestRewardChoices(
        int choiceCount,
        System.Action onClosed)
    {
        int playerLevel = ExperienceManager.Instance != null
            ? ExperienceManager.Instance.currentLevel
            : 1;

        RequestUpgradeChoices(
            new UpgradeChoiceRequest(
                playerLevel,
                isLevelUp: false,
                choiceCount,
                guaranteeBehavior: false,
                isChestReward: true,
                onClosed: onClosed,
                numericOnly: true
            )
        );
    }

    public void ShowNumericChestRewardChoices(System.Action onClosed) =>
        ShowNumericChestRewardChoices(choicesCount, onClosed);

    public void RequestNormalAnomalyChoices(System.Action onClosed) =>
        ShowChestRewardChoices(choicesCount, false, onClosed);

    private void RequestUpgradeChoices(UpgradeChoiceRequest request)
    {
        if (shuttingDown)
        {
            request.OnClosed?.Invoke();
            return;
        }
        if (isChoosingUpgrade || ConstructorOpen || reelPending || CustomDrawingPending)
        {
            pendingChoices.Enqueue(request);
            return;
        }

        if (!TryBuildChoices(request, out List<UpgradeData> choices))
        {
            request.OnClosed?.Invoke();
            return;
        }

        BeginChoiceRequest(request, choices);
    }

    private bool TryBuildChoices(
        UpgradeChoiceRequest request,
        out List<UpgradeData> choices
    )
    {
        choices = null;

        if (upgradePanelView == null)
        {
            Debug.LogError("[UpgradeManager] UpgradePanelView is not assigned.");
            return false;
        }

        if (request.IsLevelUp && TutorialController.IsActive && TutorialController.Active.NeedsFirstWeapon)
        {
            choices = orbitalRewardProvider.GetEligibleNormalRewards().OfType<OrbitalRewardData>()
                .Where(reward => reward.RequiresArenaSelection &&
                    reward.RewardKind != OrbitalRewardKind.LinkPair &&
                    OrbitalRewardProvider.GetModuleKind(reward.RewardKind).HasValue)
                .Take(request.ChoiceCount).Cast<UpgradeData>().ToList();
            if (choices.Count > 0) return true;
            Debug.LogError("[Tutorial] No eligible NEW WEAPON for first reward.");
        }
        if (request.IsLevelUp && !request.RingOfferEvaluated)
        {
            request.RingOfferEvaluated = true;
            request.OfferNewRing = RunStateManager.Instance.OrbitalStationState
                .BeginLevelUpOpportunity(request.PlayerLevel, Random.value);
        }
        choices = orbitalRewardProvider?.BuildChoices(request.ChoiceCount, request.OfferNewRing) ??
            new List<UpgradeData>();

        if (choices.Count > 0)
            return true;

        if (request.IsChestReward)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.LogWarning(
                $"[UpgradeManager] No chest rewards available for level " +
                $"{request.PlayerLevel}."
            );
#endif
        }
        else
        {
            Debug.LogWarning(
                $"[UpgradeManager] No upgrades available for level " +
                $"{request.PlayerLevel}."
            );
        }

        return false;
    }

    private void ShowChoiceRequest(
        UpgradeChoiceRequest request,
        IReadOnlyList<UpgradeData> choices
    )
    {
        if (request.IsLevelUp && !levelUpAudioAnnounced)
        {
            levelUpAudioAnnounced = true;
            AudioService.Instance?.Play(AudioCueId.LevelUp);
        }

        if (request.IsChestReward)
        {
            upgradePanelView.ShowWorldEventReward(
                "reward.panel.title",
                "reward.panel.choose",
                choices,
                SelectUpgrade
            );
        }
        else
        {
            upgradePanelView.Show(
                request.PlayerLevel,
                choices,
                SelectUpgrade
            );
        }
        RewardOpened?.Invoke(upgradePanelView);
    }

    private void SelectUpgrade(UpgradeData upgrade)
    {
        if (!isChoosingUpgrade || currentChoices == null || !currentChoices.Contains(upgrade) ||
            orbitalRewardFlow != null)
            return;

        if (selectRouteReward != null)
        {
            selectRouteReward(upgrade);
            return;
        }

        if (upgrade is OrbitalRewardData orbitalReward)
        {
            SelectOrbitalReward(orbitalReward);
            return;
        }

        bool applied = TryGrantUpgrade(upgrade, out ItemGrantResult grantResult);

        if (!applied)
        {
            Debug.LogWarning(
                $"[UpgradeManager] Could not grant " +
                $"'{upgrade?.upgradeName ?? "NULL"}' ({grantResult}). " +
                "Refreshing eligible choices."
            );
            RefreshChoicesAfterGrantFailure();
            return;
        }

        AudioService.Instance?.Play(AudioCueId.RewardSelect);
        CompleteGrantedReward(upgrade);
    }

    private void SelectOrbitalReward(OrbitalRewardData reward)
    {
        // Targets may have changed since the hand was shown.
        if (!orbitalRewardProvider.IsEligible(reward.RewardKind))
        {
            RefreshChoicesAfterGrantFailure();
            return;
        }

        if (reward.BodyUpgrade != null)
        {
            if (TryGrantUpgrade(reward.BodyUpgrade,
                    out ItemGrantResult bodyResult))
            {
                AudioService.Instance?.Play(AudioCueId.RewardSelect);
                CompleteGrantedReward(reward);
            }
            else
            {
                Debug.LogWarning($"[OrbitalRewards] Subject reward failed: {bodyResult}.");
                RefreshChoicesAfterGrantFailure();
            }
            return;
        }

        OrbitalStationRuntime station = orbitalStation;
        if (station == null || station.RewardFlow == null)
        {
            RefreshChoicesAfterGrantFailure();
            return;
        }
        upgradePanelView?.Hide();
        orbitalRewardFlow = station.RewardFlow;
        bool immediatePart = orbitalRewardFlow.GrantsPartToReserveImmediately(reward);
        bool started = orbitalRewardFlow.Begin(reward, () =>
        {
            if (immediatePart) RewardChosen?.Invoke(reward);
            CompleteGrantedReward(reward);
        }, ReturnToCurrentChoices);
        if (started)
        {
            AudioService.Instance?.Play(AudioCueId.RewardSelect);
            if (!immediatePart) RewardChosen?.Invoke(reward);
        }
        if (!started && isChoosingUpgrade)
        {
            orbitalRewardFlow = null;
            RefreshChoicesAfterGrantFailure();
        }
    }

    private void ReturnToCurrentChoices()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (debugCatalogueReward) { CloseUpgradeSelection(); return; }
#endif
        orbitalRewardFlow = null;
        if (shuttingDown || !isChoosingUpgrade)
            return;
        if (!hasCurrentRequest)
        {
            OrbitalRewardData directReward = currentChoices != null &&
                currentChoices.Count == 1
                    ? currentChoices[0] as OrbitalRewardData
                    : null;
            if (directReward != null && orbitalRewardProvider != null &&
                orbitalRewardProvider.IsEligible(directReward.RewardKind) &&
                orbitalStation != null && orbitalStation.RewardFlow != null)
            {
                orbitalRewardFlow = orbitalStation.RewardFlow;
                bool restarted = orbitalRewardFlow.Begin(
                    directReward,
                    () => CompleteGrantedReward(directReward),
                    ReturnToCurrentChoices);
                if (restarted)
                    return;
            }
            Debug.LogWarning(
                "[UpgradeManager] Direct reel reward is no longer eligible; " +
                "closing without substituting another reward.");
            CloseUpgradeSelection();
            return;
        }
        currentChoices?.RemoveAll(choice => choice is OrbitalRewardData orbital &&
            !orbitalRewardProvider.IsEligible(orbital.RewardKind));
        if (currentChoices != null && currentChoices.Count > 0)
            ShowChoiceRequest(currentRequest, currentChoices);
        else
            RefreshChoicesAfterGrantFailure();
    }

    private void RefreshChoicesAfterGrantFailure()
    {
        // Keep the presented hand. A rejected choice must never trigger a hidden reroll.
        currentChoices?.RemoveAll(choice => choice is OrbitalRewardData orbital &&
            !orbitalRewardProvider.IsEligible(orbital.RewardKind));
        if (hasCurrentRequest && currentChoices != null && currentChoices.Count > 0)
        {
            ShowChoiceRequest(currentRequest, currentChoices);
            return;
        }

        Debug.LogWarning(
            "[UpgradeManager] No eligible upgrades remain after grant failure. " +
            "Closing the selection without leaving the game paused."
        );
        CloseUpgradeSelection();
    }

    private bool TryGrantUpgrade(
        UpgradeData upgrade,
        out ItemGrantResult grantResult)
    {
        grantResult = ItemGrantResult.Invalid;

        if (upgradeApplier == null)
        {
            Debug.LogError("[UpgradeManager] UpgradeApplier is not assigned.");
            return false;
        }

        RunStateManager runState = RunStateManager.EnsureExists();

        if (!UpgradeEligibilityRules.IsWeaponCompatible(
                upgrade,
                WeaponUpgradeCapabilityResolver.GetCurrentCapabilities()))
        {
            grantResult = ItemGrantResult.IncompatibleWeapon;
            return false;
        }

        if (UpgradeEligibilityRules.HasExclusiveConflict(
                upgrade,
                runState.ItemSlots))
        {
            grantResult = ItemGrantResult.ExclusiveConflict;
            return false;
        }

        if (!runState.ItemSlots.CanAccept(upgrade))
        {
            grantResult = runState.ItemSlots.GetLevel(upgrade) >=
                RunItemSlots.MaxItemLevel
                ? ItemGrantResult.MaxLevel
                : ItemGrantResult.RequiresReplacement;
            return false;
        }

        int nextLevel = runState.ItemSlots.GetLevel(upgrade) + 1;
        if (!upgradeApplier.Apply(upgrade, nextLevel))
            return false;

        grantResult = runState.ItemSlots.TryAdd(upgrade);

        if (grantResult != ItemGrantResult.Added &&
            grantResult != ItemGrantResult.LeveledUp)
        {
            Debug.LogError(
                $"[UpgradeManager] Slot state changed while granting " +
                $"'{upgrade.upgradeName}' ({grantResult})."
            );
            return false;
        }

        runState.RegisterUpgrade(upgrade);
        return true;
    }

    private void CompleteGrantedReward(UpgradeData upgrade)
    {
        nextLevelChoice = Time.time + CombatGap;
        RewardCommitted?.Invoke(upgrade);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugRewardCommitted?.Invoke(upgrade);
#endif
        System.Action<UpgradeData> committed = directRewardCommitted;
        directRewardCommitted = null;
        committed?.Invoke(upgrade);
        CloseUpgradeSelection();
    }

    private void CloseUpgradeSelection()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        debugCatalogueReward = false;
#endif
        if (upgradePanelView != null)
            upgradePanelView.Hide();

        isChoosingUpgrade = false;
        orbitalRewardFlow = null;
        hasCurrentRequest = false;
        directRewardCommitted = null;
        System.Action onClosed = currentOnClosed;
        currentOnClosed = null;
        onClosed?.Invoke();

        if (reelPending) RestoreRewardTimeScale();
        ResumeAfterCustomDrawing();
    }

    public void ResumeAfterCustomDrawing()
    {
        if (shuttingDown || ConstructorOpen || isChoosingUpgrade || reelPending || CustomDrawingPending) return;
        while (pendingChoices.Count > 0)
        {
            UpgradeChoiceRequest nextRequest = pendingChoices.Dequeue();

            if (!TryBuildChoices(nextRequest, out List<UpgradeData> choices))
            {
                nextRequest.OnClosed?.Invoke();
                continue;
            }

            // A request queued during authoring may start after drawing restored gameplay time.
            if (Time.timeScale > 0f) previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            isChoosingUpgrade = true;
            currentRequest = nextRequest;
            levelUpAudioAnnounced = false;
            hasCurrentRequest = true;
            currentOnClosed = nextRequest.OnClosed;
            currentChoices = choices;
            ShowChoiceRequest(nextRequest, choices);
            return;
        }

        RestoreRewardTimeScale();
        InvokeIdleCallbacksIfReady();
    }

    private void ResumeAfterConstructor()
    {
        if (shuttingDown || Time.timeScale <= 0f || SceneTransitionOverlay.IsTransitioning ||
            RunStateManager.Instance?.IsRunEnded == true) return;
        previousTimeScale = Time.timeScale;
        ResumeAfterCustomDrawing();
    }

    private void RestoreRewardTimeScale()
    {
        if (CustomDrawingPending) return;
        PauseMenuUI pause = FindFirstObjectByType<PauseMenuUI>();
        if (pause == null || !pause.IsPaused) Time.timeScale = previousTimeScale;
    }

    private void BeginChoiceRequest(UpgradeChoiceRequest request,
        List<UpgradeData> choices)
    {
        orbitalStation?.InputOwner?.PrepareForExternalPause();
        isChoosingUpgrade = true;
        previousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        currentRequest = request;
        levelUpAudioAnnounced = false;
        hasCurrentRequest = true;
        currentOnClosed = request.OnClosed;
        currentChoices = choices;
        ShowChoiceRequest(request, choices);
    }

    private void InvokeIdleCallbacksIfReady()
    {
        if (isChoosingUpgrade || ConstructorOpen || reelPending || pendingChoices.Count > 0 || CustomDrawingPending)
            return;

        while (idleCallbacks.Count > 0 && !ConstructorOpen && !isChoosingUpgrade && !reelPending && pendingChoices.Count == 0 && !CustomDrawingPending)
            idleCallbacks.Dequeue()?.Invoke();
    }

}
