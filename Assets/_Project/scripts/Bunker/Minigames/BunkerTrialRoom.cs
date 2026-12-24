using TMPro;
using UnityEngine;

// Owns only the room boundary, temporary combat composition and bunker restoration.
// All combat, XP, reward cards, anomalies and settlement are shared production systems.
public sealed class BunkerTrialRoom : MonoBehaviour
{
    [SerializeField] private BoxCollider2D entryZone;
    [SerializeField] private GameObject gate;
    [SerializeField] private GameObject combatTemplate;
    [SerializeField] private CameraFollow cameraFollow;
    [SerializeField] private BunkerCursorInteractor bunkerCursor;
    [SerializeField] private GameObject bunkerHud;
    [SerializeField] private BunkerRunSummaryPresenter summaryPresenter;
    [SerializeField] private TMP_Text roomLabel;
    [SerializeField] private StageProfileData stage;
    [SerializeField] private WorldRuleData worldRule;
    [SerializeField] private LocalAnomalyData anomaly;
    [SerializeField] private EnemyBomberMovement minePrefab;

    private readonly TrialEntryState entry = new();
    private GameObject bunkerActor, combat;
    private CharacterSpawner characters;
    private LevelModifiersApplier modifiers;
    private HUDManager hud;
    private Vector3 savedPosition;
    private Transform savedCameraTarget;
    private bool savedHud, savedCursor;
    private float savedScale;
    private RunSummary pendingResult;
    private int shownCountdown = -1;
    public TrialEntryPhase EntryPhase => entry.Phase;
    public Vector2 EntryCenter => entryZone != null ? entryZone.bounds.center : transform.position;
    public bool IsCombatReady => combat != null && characters != null && characters.Station is { IsInitialized: true } &&
        modifiers != null && modifiers.IsInitialized && hud != null && hud.IsPlayerBound;

    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
        if (combat != null && RunStateManager.Instance?.IsTrialRun == true)
            RunStateManager.Instance.EndRun(RunEndReason.ReturnedToBunker);
        if (combat != null) RestoreBunker();
    }
    private void Start() { gate.SetActive(false); RefreshLanguage(default); }
    private void RefreshLanguage(GameLanguage _)
    {
        if (roomLabel == null) return;
        roomLabel.text = entry.Phase == TrialEntryPhase.Countdown
            ? Mathf.CeilToInt(entry.Remaining).ToString()
            : LocalizationService.EnsureExists().Get("trial.title");
    }

    private void Update()
    {
        if (pendingResult != null)
        {
            var result = pendingResult;
            pendingResult = null;
            RunStateManager.Instance?.TryConsumeLastRunSummary(out _); // already presented by this room; no stale summary on next bunker load
            RestoreBunker();
            if (roomLabel != null) roomLabel.text = $"{result.RunTime:0}/90  +{result.GoldEarned}";
            summaryPresenter?.PresentLocalTrial(result);
            return;
        }
        if (combat != null) return;
        var actor = PlayerRuntimeReference.CachedPlayer;
        if (actor == null || entryZone == null) return;
        bool inside = entryZone.OverlapPoint(actor.transform.position);
        if (inside) entry.Enter(); else entry.Leave();
        if (entry.Phase == TrialEntryPhase.Countdown)
        {
            int seconds = Mathf.CeilToInt(entry.Remaining);
            if (shownCountdown != seconds) { shownCountdown = seconds; RefreshLanguage(default); }
            if (!SceneTransitionOverlay.IsTransitioning && BunkerContext.Instance?.Panels?.IsAnyPanelOpen != true && entry.Advance(Time.deltaTime))
                BeginTrial(actor);
        }
        else if (shownCountdown >= 0)
        {
            shownCountdown = -1;
            RefreshLanguage(default);
        }
    }

    private void BeginTrial(GameObject actor)
    {
        if (combatTemplate == null || combatTemplate.activeSelf || cameraFollow == null || gate == null || stage == null || worldRule == null || anomaly == null ||
            RunStateManager.Instance == null || !RunStateManager.Instance.IsRunEnded)
        {
            entry.Finish();
            Debug.LogError("[BunkerTrialRoom] Authored room or run context missing.", this);
            return;
        }
        bunkerActor = actor;
        savedPosition = actor.transform.position;
        savedCameraTarget = cameraFollow.target;
        savedScale = Time.timeScale;
        savedHud = bunkerHud != null && bunkerHud.activeSelf;
        savedCursor = bunkerCursor != null && bunkerCursor.enabled;
        combat = Instantiate(combatTemplate, transform);
        characters = combat.GetComponentInChildren<CharacterSpawner>(true);
        var enemies = combat.GetComponentInChildren<EnemySpawner>(true);
        var area = combat.GetComponentInChildren<GameplayAreaService>(true);
        modifiers = combat.GetComponentInChildren<LevelModifiersApplier>(true);
        hud = combat.GetComponentInChildren<HUDManager>(true);
        var rewards = combat.GetComponentInChildren<UpgradeManager>(true);
        var end = combat.GetComponentInChildren<RunEndService>(true);
        var character = RunSelectionManager.Instance.SelectedCharacter ?? characters?.DefaultCharacter;
        if (character == null || characters == null || enemies == null || area == null || modifiers == null || hud == null || rewards == null || end == null)
        {
            Debug.LogError("[BunkerTrialRoom] Shared combat prefab bindings are incomplete.", this);
            RestoreBunker();
            return;
        }
        RunStateManager.Instance.BeginTrialRun(character, stage, worldRule, anomaly);
        RunStateManager.Instance.SetLocalTrialRuntimeRoot(combat.transform);
        characters.transform.position = savedPosition;
        characters.BindScene(hud, rewards);
        enemies.BindScene(characters, area);
        modifiers.BindScene(characters, enemies);
        var dynamics = combat.AddComponent<BunkerTrialArenaDynamics>();
        dynamics.Configure(area, combat.GetComponentInChildren<LevelAnomalyController>(true), enemies, minePrefab, savedPosition);
        modifiers.ConfigureLocalTrialArena(dynamics);
        end.ConfigureLocalTrial(result => pendingResult = result);
        characters.CharacterSpawned += BindCombatPlayer;
        BunkerContext.Instance?.Panels?.CloseAll(false);
        if (bunkerCursor != null) bunkerCursor.enabled = false;
        if (bunkerHud != null) bunkerHud.SetActive(false);
        bunkerActor.SetActive(false);
        PlayerRuntimeReference.Clear();
        gate.SetActive(true);
        combat.SetActive(true);
    }

    private void BindCombatPlayer(GameObject player)
    {
        cameraFollow.target = player.transform;
        cameraFollow.BeginTemporaryFocus(this, player.transform, .60f, 0f, .25f);
        characters.Station?.Interaction?.BindCamera(cameraFollow.ControlledCamera);
        hud.SetTacticalMapVisible(false);
    }

    private void RestoreBunker()
    {
        if (characters != null) characters.CharacterSpawned -= BindCombatPlayer;
        if (combat != null) { combat.SetActive(false); Destroy(combat); }
        combat = null; characters = null; modifiers = null; hud = null;
        if (gate != null) gate.SetActive(false);
        if (bunkerActor != null)
        {
            bunkerActor.transform.position = savedPosition;
            var body = bunkerActor.GetComponent<Rigidbody2D>();
            if (body != null) body.position = savedPosition;
            bunkerActor.SetActive(true);
            PlayerRuntimeReference.Bind(bunkerActor);
        }
        if (cameraFollow != null)
        {
            cameraFollow.EndTemporaryFocus(this, .2f);
            cameraFollow.target = savedCameraTarget;
        }
        if (bunkerHud != null) bunkerHud.SetActive(savedHud);
        if (bunkerCursor != null) bunkerCursor.enabled = savedCursor;
        Time.timeScale = savedScale > 0f ? savedScale : 1f;
        shownCountdown = -1;
        entry.Finish();
    }
}
