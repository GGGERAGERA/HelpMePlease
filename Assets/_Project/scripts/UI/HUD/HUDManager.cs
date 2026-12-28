using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using Subject42.Combat.OrbitalStation;

public class HUDManager : MonoBehaviour
{
    private const int ProductionSectorCount =
        RunRoute.ExplorationSectorCount;

    public static HUDManager Instance { get; private set; }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public bool DebugHudVisible { get; private set; } = true;
    private readonly System.Collections.Generic.Dictionary<Graphic, bool> captureGraphics = new();
    private bool captureMapVisible;
    public void DebugSetHudVisible(bool visible)
    {
        if (DebugHudVisible == visible) return;
        if (!visible) captureMapVisible = tacticalMap != null && tacticalMap.IsVisible;
        DebugHudVisible = visible;
        if (visible)
        {
            foreach (var item in captureGraphics) if (item.Key != null) item.Key.enabled = item.Value;
            captureGraphics.Clear();
            tacticalMap?.SetVisible(captureMapVisible);
            return;
        }
        // Only authored gameplay presentation; leave pause/rewards and danger markers alone.
        Component[] views = { informationGroup, combatVitals, healthBar, healthSlider, healthText,
            experienceBar, experienceSlider, experienceText, levelText, killsCounter,
            goldCounter, killsText, currencyText, timerText, threatPanel, bulletTimeView,
            dashCooldownView, routeProgressView, interactionPrompt, constructorHint,
            runMessages != null ? runMessages.View : null, targetTracker, tacticalMap,
            bossHpPanel != null ? bossHpPanel.transform : null, lowHpVignette };
        foreach (var view in views)
            if (view != null)
                foreach (var graphic in view.GetComponentsInChildren<Graphic>(true))
                {
                    if (graphic.GetComponentInParent<WorldEventMarker>(true) != null) continue;
                    if (!captureGraphics.ContainsKey(graphic)) captureGraphics.Add(graphic, graphic.enabled);
                    graphic.enabled = false;
                }
        // Hide the map's presentation root too: future dynamic markers stay hidden.
        tacticalMap?.SetVisible(false);
    }
#endif

    [Header("Health")]
    [SerializeField] private Slider healthSlider;
    [SerializeField] private TextMeshProUGUI healthText;
    [SerializeField] private HudBar healthBar;

    [Header("Experience")]
    [SerializeField] private Slider experienceSlider;
    [SerializeField] private TextMeshProUGUI levelText;
    [SerializeField] private TextMeshProUGUI experienceText;
    [SerializeField] private HudBar experienceBar;
    [SerializeField] private GameplayTargetTracker targetTracker;

    [Header("Stats")]
    [SerializeField] private TextMeshProUGUI killsText;
    [SerializeField] private TextMeshProUGUI currencyText;
    [SerializeField] private HudIconNumber killsCounter;
    [SerializeField] private HudIconNumber goldCounter;

    [Header("Timer")]
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private CombatVitalsHud combatVitals;
    [SerializeField] private OrbitalRelayHud relayReadout;
    internal OrbitalRelayHud RelayReadout => relayReadout;
    private OrbitalStationRuntime boundStation;

    [Header("Threat")]
    [SerializeField] private RectTransform threatPanel;
    [SerializeField] private RunPressureMeter pressureMeter;
    [SerializeField] private BulletTimeHudView bulletTimeView;
    [SerializeField] private ConstructorHudHint constructorHint;
    [SerializeField] private ControlOnboarding orbitalControls;
    internal ControlOnboarding OrbitalControls => orbitalControls;

    [Header("Dash")]
    [SerializeField] private DashCooldownView dashCooldownView;

    [Header("Route Progress")]
    [SerializeField] private RunRouteProgressView routeProgressView;
    [SerializeField] private RunFlowController runFlow;
    [SerializeField] private PauseMenuUI pauseMenu;
    [SerializeField] private InteractionPromptUI interactionPrompt;
    [SerializeField] private RunMessageService runMessages;
    [SerializeField] private CanvasGroup informationGroup;
    [SerializeField] private ExpeditionTaskHud expeditionTaskHud;
    private PlayerHealth boundPlayer;
    [SerializeField] private RunThreatController threat;
    [SerializeField] private CameraShake cameraShake;
    private EnemyHealth boundBoss;
    private WorldEventMarker bossMarker;

    public bool IsInformationVisible => runStateManager?.IsFiringRange != true && boundPlayer != null && !boundPlayer.IsDead &&
        runStateManager != null && !runStateManager.IsRunEnded &&
        runFlow != null && runFlow.Phase != RunPhase.Victory && runFlow.Phase != RunPhase.Stopped &&
        !(runFlow.IsLevelCompleted && runFlow.Phase == RunPhase.NormalSector) && !pauseMenu.IsPaused &&
        !SceneTransitionOverlay.IsTransitioning && Time.timeScale > 0f &&
        (UpgradeManager.Instance == null || UpgradeManager.Instance.IsRewardQueueIdle);

    public bool IsBossForegroundVisible =>
        (runFlow != null && runFlow.Phase == RunPhase.FinalBossIntro) ||
        (bossHpPanel != null && bossHpPanel.activeInHierarchy);

    [Header("Low HP")]
    [SerializeField] private CanvasGroup lowHpVignette;
    [SerializeField] private float lowHpThreshold = 0.3f;
    [SerializeField, Min(.05f)] private float damagePulseDuration = .24f;
    [SerializeField, Range(0f, 1f)] private float damagePulseAlpha = .45f;
    private float lowHpBaseline;
    private float damagePulseEndsAt;

    [Header("Boss HP")]
    [SerializeField] private GameObject bossHpPanel;
    [SerializeField] private Slider bossHpSlider;
    [SerializeField] private TextMeshProUGUI bossNameText;

    [Header("World Event Marker")]
    [SerializeField] private WorldEventMarker worldEventMarker;
    private WorldEvent worldEventMarkerOwner;

    [Header("Tactical Map")]
    [SerializeField] private TacticalMapHUD tacticalMap;
    [SerializeField] private WorldLootRewardReel lootReel;
    private RunStatsManager runStatsManager;
    private RunStateManager runStateManager;
    private int lastDisplayedTimerSecond = int.MinValue;
    private int displayedLevel = 1;
    private string displayedBossName;
    private void OnEnable()
    {
        LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
        EnemyHealth.Spawned += BindBoss;
        EnemyHealth.Despawned += ReleaseBoss;
        if (threat != null) { threat.ThreatChanged += SetThreat; threat.TierIncreased += ShowThreatIncrease; SetThreat(threat.ThreatValue, threat.DisplayedTier); }
        if (boundPlayer != null) { boundPlayer.HealthChanged += SetHealth; boundPlayer.DamageTaken += PulsePlayerDamage; SetHealth(boundPlayer.CurrentHealth, boundPlayer.MaxHealth); }
        foreach (var enemy in EnemyHealth.ActiveInstances) BindBoss(enemy);
    }
    private void OnDisable()
    {
        EnemyHealth.Spawned -= BindBoss;
        EnemyHealth.Despawned -= ReleaseBoss;
        if (threat != null) { threat.ThreatChanged -= SetThreat; threat.TierIncreased -= ShowThreatIncrease; }
        if (boundPlayer != null) { boundPlayer.HealthChanged -= SetHealth; boundPlayer.DamageTaken -= PulsePlayerDamage; }
        HideLowHpVignette();
        ReleaseBoss(boundBoss);
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
    }
    private void RefreshLanguage(GameLanguage language)
    {
        var localization = LocalizationService.EnsureExists();
        if (levelText != null) levelText.text = displayedLevel.ToString();
        if (bossNameText != null && displayedBossName != null) bossNameText.text = localization.Get(displayedBossName);
    }

    private readonly Vector3[] framingCorners = new Vector3[4];

    // Screen-space allowance from the existing authored HUD; never moves the player/station.
    public Rect GetOrbitalSafePixelRect(Camera camera, bool includeMessage = true)
    {
        Rect pixels = camera.pixelRect;
        Rect device = Screen.safeArea;
        Rect safe = Rect.MinMaxRect(Mathf.Max(pixels.xMin, device.xMin), Mathf.Max(pixels.yMin, device.yMin),
            Mathf.Min(pixels.xMax, device.xMax), Mathf.Min(pixels.yMax, device.yMax));
        float padding = pixels.height * .015f;
        void Reserve(Component component, bool bottom)
        {
            if (component == null || !component.gameObject.activeInHierarchy || component.transform is not RectTransform rect) return;
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            rect.GetWorldCorners(framingCorners);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var corner in framingCorners)
            {
                float y = RectTransformUtility.WorldToScreenPoint(uiCamera, corner).y;
                min = Mathf.Min(min, y); max = Mathf.Max(max, y);
            }
            if (bottom && max < pixels.center.y) safe.yMin = Mathf.Max(safe.yMin, max + padding);
            if (!bottom && min > pixels.center.y) safe.yMax = Mathf.Min(safe.yMax, min - padding);
        }
        Reserve(experienceSlider, true);
        Reserve(dashCooldownView, true);
        if (IsInformationVisible) Reserve(routeProgressView, false);
        if (bossHpPanel != null && bossHpPanel.activeInHierarchy) Reserve(bossHpPanel.transform, false);
        if (includeMessage && IsInformationVisible && runMessages.View.IsPanelVisible)
            Reserve(runMessages.View, false);
        void ReserveSide(Component component, bool left)
        {
            if (component == null || !component.gameObject.activeInHierarchy || component.transform is not RectTransform rect) return;
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            rect.GetWorldCorners(framingCorners);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var corner in framingCorners)
            {
                float x = RectTransformUtility.WorldToScreenPoint(uiCamera, corner).x;
                min = Mathf.Min(min, x); max = Mathf.Max(max, x);
            }
            if (left && max < pixels.center.x) safe.xMin = Mathf.Max(safe.xMin, max + padding);
            if (!left && min > pixels.center.x) safe.xMax = Mathf.Min(safe.xMax, min - padding);
        }
        ReserveSide(healthSlider, true);
        ReserveSide(threatPanel, true);
        if (IsInformationVisible && expeditionTaskHud != null && expeditionTaskHud.HasTask) ReserveSide(expeditionTaskHud, true);
        if (tacticalMap != null) ReserveSide(tacticalMap.LayoutRoot, false);
        return safe;
    }

    private void Awake()
    {
        Instance = this;


        if (bossHpPanel != null)
            bossHpPanel.SetActive(false);

        if (tacticalMap == null || targetTracker == null || lootReel == null || runFlow == null || pauseMenu == null ||
            informationGroup == null || orbitalControls == null || interactionPrompt == null || runMessages == null ||
            threatPanel == null || pressureMeter == null || bulletTimeView == null)
        {
            Debug.LogError("[HUDManager] Authored HUD or scene references are missing.", this);
            enabled = false;
            return;
        }

        combatVitals?.SetVisible(false);
        HideLowHpVignette();
    }

    private void Start()
    {
        runStatsManager = RunStatsManager.Instance;
        runStateManager = RunStateManager.Instance;
        if (runStateManager?.IsTrialRun == true) threatPanel.gameObject.SetActive(false);

        if (runStateManager != null && runStateManager.CurrentSector != null)
        {
            routeProgressView?.ShowCurrent(
                runStateManager.CurrentSector.SectorNumber,
                ProductionSectorCount
            );
        }
        else
        {
            routeProgressView?.Hide();
        }

        if (runStatsManager != null)
            runStatsManager.RewardRelevantStatsChanged += RefreshRunCurrency;
        if (runStateManager != null)
        {
            runStateManager.CurrentRewardChanged += RefreshRunCurrency;
            runStateManager.RegisterSceneCleanup(ReleaseRunScene);
        }

        RefreshRunCurrency();
    }

    private void OnDestroy()
    {
        UnbindRunSubscriptions();
        if (Instance == this) Instance = null;
    }

    private void UnbindRunSubscriptions()
    {
        if (runStatsManager != null)
            runStatsManager.RewardRelevantStatsChanged -= RefreshRunCurrency;
        if (runStateManager != null)
        {
            runStateManager.CurrentRewardChanged -= RefreshRunCurrency;
            runStateManager.UnregisterSceneCleanup(ReleaseRunScene);
        }
        runStateManager = null;
        runStatsManager = null;
    }

    private void ReleaseRunScene()
    {
        UnbindRunSubscriptions();
        combatVitals?.SetVisible(false);
        HideBossHp();
        ClearWorldEventMarker();
        HideLowHpVignette();
        runMessages?.View?.HideInstant();
        enabled = false;
    }

    public static string ResolveObjectiveKey(RunPhase phase, bool exitAvailable) => phase switch
    {
        RunPhase.NormalSector => exitAvailable ? "hud.objective.exit" : "hud.objective.survive",
        RunPhase.WaitingForRewards or RunPhase.FinalBossIntro => "hud.objective.prepare",
        RunPhase.FinalBossCombat => "hud.objective.boss",
        _ => null
    };

    private void LateUpdate()
    {
        if (damagePulseEndsAt > 0f) RefreshDamageVignette();
        bool visible = IsInformationVisible;
        informationGroup.alpha = visible ? 1f : 0f;
        RefreshRunCounters();
        if (combatVitals != null)
        {
            combatVitals.SetVisible(visible);
            var relay = runFlow.ActiveRelay;
            bool showRelay = relayReadout != null && relay != null;
            if (relayReadout != null && relayReadout.gameObject.activeSelf != showRelay)
                relayReadout.gameObject.SetActive(showRelay);
            combatVitals.Refresh(boundStation, relayReadout == null ? relay : null, showRelay);
        }
        if (runStateManager == null || runStateManager.CurrentSector == null || runFlow == null)
            return;

        if (runStateManager.Trial is TrialSession trial)
        {
            string waveKey = trial.Wave switch
            {
                0 => "trial.wave.stasis",
                1 => "trial.wave.gravity",
                _ => "trial.wave.berserk"
            };
            routeProgressView.ShowObjective(trial.Wave + 1, 3, waveKey, null, runStateManager.AnomalyInventory);
            return;
        }
        bool exitAvailable = false;
        var exits = ProductionSectorExit.ActiveExits;
        for (int i = 0; i < exits.Count; i++)
        {
            var exit = exits[i];
            if (exit.gameObject.scene == gameObject.scene && exit.IsAvailable)
            { exitAvailable = true; break; }
        }

        ProductionAnomalySite special = null;
        if (runFlow.Phase == RunPhase.NormalSector)
        {
            var sites = ProductionAnomalySite.ActiveSites;
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site.gameObject.scene == gameObject.scene && site.IsSpecial && site.IsMapVisible && !site.IsCompleted)
                { special = site; break; }
            }
        }

        string objective = runStateManager.CurrentConfig.IsEscapeFinal && !runStateManager.FinalObjectiveSatisfied && runFlow.Phase == RunPhase.NormalSector
            ? "escape.final.relay_objective" : ResolveObjectiveKey(runFlow.Phase, exitAvailable);
        routeProgressView.ShowObjective(runStateManager.CurrentSector.SectorNumber,
            ProductionSectorCount, objective, special, runStateManager.AnomalyInventory);
    }

    private void RefreshRunCounters()
    {
        if (timerText != null && runFlow != null)
        {
            int seconds = Mathf.CeilToInt(runFlow.ExitMinimumTimeRemaining);
            if (seconds != lastDisplayedTimerSecond)
            {
                lastDisplayedTimerSecond = seconds;
                timerText.SetText("{0}:{1:00}", seconds / 60, seconds % 60);
                if (runStateManager?.IsTrialRun == true) RefreshRunCurrency();
            }
        }
        RunStateManager runState = RunStateManager.Instance;
        killsCounter.SetValue(runState != null ? runState.GetCurrentRunKills() : 0);
    }

    public void SetHealth(float currentHealth, float maxHealth)
    {
        healthBar.SetValue(currentHealth, maxHealth);
        UpdateLowHpVignette(currentHealth, maxHealth);
    }

    public void SetThreat(float value, ThreatTier tier)
    {
        pressureMeter.SetValue(value);
    }

    public void SetCurrentRunCurrency(int amount) => goldCounter.SetValue(amount);

    public bool IsPlayerBound { get; private set; }

    public void BindPlayer(GameObject player)
    {
        IsPlayerBound = player != null;
        combatVitals?.ShowSubject(player != null ? RunStateManager.Instance?.SelectedCharacter : null);
        boundStation = combatVitals != null && player != null ? player.GetComponentInChildren<OrbitalStationRuntime>() : null;
        bulletTimeView.Bind(player);
        constructorHint?.Bind(player);
        if (boundPlayer != null) { boundPlayer.HealthChanged -= SetHealth; boundPlayer.DamageTaken -= PulsePlayerDamage; }
        boundPlayer = player != null ? player.GetComponent<PlayerHealth>() : null;
        if (boundPlayer != null)
        {
            if (isActiveAndEnabled) { boundPlayer.HealthChanged += SetHealth; boundPlayer.DamageTaken += PulsePlayerDamage; }
            SetHealth(boundPlayer.CurrentHealth, boundPlayer.MaxHealth);
            player.GetComponent<PlayerFeedbackPresentation>()?.BindCamera(cameraShake);
        }
        interactionPrompt.Bind(player != null ? player.GetComponent<PlayerInteractor>() : null);
        CharacterMovement2D movement = player != null
            ? player.GetComponent<CharacterMovement2D>()
            : null;
        dashCooldownView?.Bind(movement);
        tacticalMap?.BindPlayer(player != null ? player.transform : null);
        targetTracker.BindPlayer(player != null ? player.transform : null);
    }

    private void ShowThreatIncrease(ThreatTier tier) => runMessages.ShowCustom("run.threatIncreased", "run.pressureIncreased", 1.8f);
    private void BindBoss(EnemyHealth enemy)
    {
        if (!enemy.IsBoss || enemy.IsDead || enemy.gameObject.scene != gameObject.scene) return;
        ReleaseBoss(boundBoss);
        boundBoss = enemy;
        enemy.OnHealthChanged.AddListener(UpdateBossHp);
        enemy.OnDied += ReleaseBoss;
        ShowBossHp(enemy.BossName, enemy.CurrentHealth, enemy.MaxHealth);
        bossMarker = CreateWorldEventMarker(enemy.transform, enemy.BossName);
        if (bossMarker != null) bossMarker.ConfigureAsBossIndicator();
    }
    private void ReleaseBoss(EnemyHealth enemy)
    {
        if (enemy == null || enemy != boundBoss) return;
        enemy.OnHealthChanged.RemoveListener(UpdateBossHp);
        enemy.OnDied -= ReleaseBoss;
        boundBoss = null;
        RemoveWorldEventMarker(bossMarker);
        bossMarker = null;
        HideBossHp();
    }

    public bool IsTacticalMapVisible =>
        tacticalMap != null && tacticalMap.IsVisible;

    public void SetTacticalMapVisible(bool visible)
    {
        tacticalMap?.SetVisible(visible);
    }

    private void RefreshRunCurrency()
    {
        RunStateManager runState = RunStateManager.Instance;
        int amount = runState != null
            ? runState.GetCurrentGoldReward(runState.IsTrialRun ? RunEndReason.PlayerDied : RunEndReason.ReturnedToBunker)
            : 0;

        SetCurrentRunCurrency(amount);
    }

    public void SetExperience(int currentExp, int requiredExp, int level)
    {
        experienceBar.SetValue(currentExp, requiredExp);

        if (levelText != null)
        {
            displayedLevel = level;
            levelText.text = level.ToString();
        }


    }
    private void UpdateLowHpVignette(float currentHealth, float maxHealth)
    {
        if (lowHpVignette == null || maxHealth <= 0f)
            return;

        float healthPercent = currentHealth / maxHealth;

        float danger = 1f - (healthPercent / lowHpThreshold);
        lowHpBaseline = healthPercent > lowHpThreshold ? 0f : Mathf.Lerp(0.15f, 0.55f, danger);
        RefreshDamageVignette();
    }

    private void PulsePlayerDamage()
    {
        if (boundPlayer == null || boundPlayer.IsDead) return;
        damagePulseEndsAt = Time.unscaledTime + damagePulseDuration;
        RefreshDamageVignette();
    }

    private void RefreshDamageVignette()
    {
        if (lowHpVignette == null) return;
        float remaining = Mathf.Clamp01((damagePulseEndsAt - Time.unscaledTime) / damagePulseDuration);
        lowHpVignette.alpha = Mathf.Max(lowHpBaseline, damagePulseAlpha * remaining * remaining);
        if (remaining <= 0f) damagePulseEndsAt = 0f;
    }


    public void ShowBossHp(string bossName, float currentHp, float maxHp)
    {
        if (bossHpPanel != null)
            bossHpPanel.SetActive(true);

        displayedBossName = bossName;
        if (bossNameText != null)
            bossNameText.text = LocalizationService.EnsureExists().Get(bossName);

        UpdateBossHp(currentHp, maxHp);
    }

    public void UpdateBossHp(float currentHp, float maxHp)
    {
        if (bossHpSlider == null)
            return;

        bossHpSlider.maxValue = maxHp;
        bossHpSlider.value = currentHp;
    }

    public void HideBossHp()
    {
        if (bossHpPanel != null)
            bossHpPanel.SetActive(false);
    }
    public void HideLowHpVignette()
    {
        damagePulseEndsAt = 0f;
        lowHpBaseline = 0f;
        if (lowHpVignette != null)
            lowHpVignette.alpha = 0f;
    }

    // The marker and HUD panels share the screen-space overlay canvas.
    internal float LimitEventMarkerY(float x, float y, float halfWidth, float clearance, float labelDepth)
    {
        if (!IsInformationVisible) return y;
        bool bottom = y <= Screen.height * .5f;
        void Avoid(RectTransform panel)
        {
            if (panel == null || !panel.gameObject.activeInHierarchy) return;
            panel.GetWorldCorners(framingCorners);
            if (x - halfWidth >= framingCorners[2].x || x + halfWidth <= framingCorners[0].x) return;
            y = bottom
                ? Mathf.Max(y, framingCorners[2].y + Mathf.Max(clearance, labelDepth) + clearance * .25f)
                : Mathf.Min(y, framingCorners[0].y - clearance);
        }
        if (bottom)
        {
            Avoid(targetTracker.LayoutRoot);
            if (orbitalControls.IsShowing) Avoid((RectTransform)orbitalControls.transform);
            Avoid((RectTransform)dashCooldownView.transform);
            Avoid(bulletTimeView.rectTransform);
            return y;
        }
        if (combatVitals != null && constructorHint != null)
        {
            ((RectTransform)combatVitals.transform).GetWorldCorners(framingCorners);
            if (x - halfWidth < framingCorners[2].x)
            {
                ((RectTransform)constructorHint.transform).GetWorldCorners(framingCorners);
                y = Mathf.Min(y, framingCorners[0].y - clearance);
            }
        }
        if (combatVitals != null) Avoid(combatVitals.ConditionStrip);
        Avoid((RectTransform)routeProgressView.transform);
        Avoid(routeProgressView.RewardStrip);
        if (IsTacticalMapVisible) Avoid(tacticalMap.LayoutRoot);
        if (bossHpPanel != null) Avoid((RectTransform)bossHpPanel.transform);
        if (relayReadout != null) Avoid((RectTransform)relayReadout.transform);
        return y;
    }

    public void ShowWorldEventMarker(WorldEvent owner, Transform target, string label)
    {
        worldEventMarkerOwner = owner;
        if (worldEventMarker != null)
            worldEventMarker.Show(target, label);
    }

    public void HideWorldEventMarker(WorldEvent owner)
    {
        if (worldEventMarkerOwner != owner) return;
        ClearWorldEventMarker();
    }

    private void ClearWorldEventMarker()
    {
        worldEventMarkerOwner = null;
        if (worldEventMarker != null)
            worldEventMarker.Hide();
    }

    public WorldEventMarker CreateWorldEventMarker(
        Transform target,
        string label)
    {
        if (worldEventMarker == null || target == null)
            return null;

        WorldEventMarker marker = Instantiate(
            worldEventMarker,
            worldEventMarker.transform.parent
        );
        marker.gameObject.SetActive(true);
        marker.Show(target, label);
        return marker;
    }

    public void RemoveWorldEventMarker(WorldEventMarker marker)
    {
        if (marker == null || marker == worldEventMarker)
            return;

        marker.Hide();
        Destroy(marker.gameObject);
    }

}
