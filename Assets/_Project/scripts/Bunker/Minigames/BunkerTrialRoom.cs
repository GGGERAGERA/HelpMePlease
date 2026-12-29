using System.Linq;
using TMPro;
using UnityEngine;

// The existing physical room hosts an isolated copy of the directed station.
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
    private bool leaving, ready;
    private GUIStyle hint;
    public float DamageDealt { get; private set; }
    public TrialEntryPhase EntryPhase => entry.Phase;
    public Vector2 EntryCenter => entryZone != null ? entryZone.bounds.center : transform.position;
    public bool IsCombatReady => ready && combat != null && characters != null && characters.Station is { IsInitialized: true } &&
        modifiers != null && modifiers.IsInitialized && hud != null && hud.IsPlayerBound;

    // Room access can disable this component before its first OnEnable.
    private void Awake()
    {
        if (roomLabel != null) roomLabel.enabled = enabled;
    }

    private void OnEnable()
    {
        if (roomLabel != null) roomLabel.enabled = true;
        LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
        RefreshLanguage(default);
    }
    private void OnDisable()
    {
        if (roomLabel != null) roomLabel.enabled = false;
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
        if (combat != null && RunStateManager.Instance?.IsFiringRange == true)
            RunStateManager.Instance.EndRun(RunEndReason.ReturnedToBunker);
        if (combat != null) RestoreBunker();
    }
    private void Start() => gate.SetActive(false);
    private void RefreshLanguage(GameLanguage _)
    {
        if (roomLabel == null) return;
        roomLabel.text = LocalizationService.EnsureExists().Get("trial.title");
    }

    private void Update()
    {
        if (leaving)
        {
            RestoreBunker();
            return;
        }
        if (combat != null)
        {
            if (!ready && characters.Station is { IsInitialized: true } && modifiers.IsInitialized && hud.IsPlayerBound)
            {
                characters.Station.Rig.ResetRangeLoadout();
                CreateTargets();
                ready = true;
            }
            if (!IsCombatReady || Time.timeScale <= 0 || characters.Station.InputOwner.IsConstructing) return;
            if (Input.GetKeyDown(KeyCode.F)) LeaveRange();
            else if (Input.GetKeyDown(KeyCode.T)) ResetLoadout();
            return;
        }
        var actor = PlayerRuntimeReference.CachedPlayer;
        if (actor == null || entryZone == null) return;
        bool inside = entryZone.OverlapPoint(actor.transform.position);
        if (inside) entry.Enter(); else entry.Leave();
        if (inside && !SceneTransitionOverlay.IsTransitioning && BunkerContext.Instance?.Panels?.IsAnyPanelOpen != true &&
            entry.Advance(TrialEntryState.Duration)) BeginTrial(actor);
    }

    public void LeaveRange()
    {
        if (IsCombatReady && !leaving) RunEndService.Instance.ReturnToBunker();
    }

    public void ResetLoadout()
    {
        if (!IsCombatReady || leaving || characters.Station.InputOwner.IsConstructing) return;
        characters.Station.Rig.ResetRangeLoadout();
        DamageDealt = 0;
    }

    private void CreateTargets()
    {
        var prefab = RunStateManager.Instance.CurrentSector.SpawnProfile.Phases
            .SelectMany(phase => phase.enemies).Select(e => e.enemyPrefab)
            .FirstOrDefault(p => p != null && p.GetComponent<EnemyCollisionHandler>() != null &&
                p.GetComponent<EnemyHealth>() != null && p.GetComponent<Rigidbody2D>() != null);
        if (prefab == null)
        {
            Debug.LogError("[FiringRange] No compatible target prefab in the starting sector.", this);
            RunEndService.Instance.ReturnToBunker();
            return;
        }
        foreach (var offset in new[] { new Vector2(-4, 2), new Vector2(0, 3), new Vector2(4, 2) })
        {
            var dummy = Instantiate(prefab, EntryCenter + offset, Quaternion.identity, combat.transform);
            dummy.name = "Range dummy";
            foreach (var behaviour in dummy.GetComponentsInChildren<MonoBehaviour>())
                if (behaviour is not (EnemyHealth or EnemyWhiteFlash or EnemyIdentity or EnemyHealthPresentation))
                    behaviour.enabled = false;
            Destroy(dummy.GetComponent<EnemyCollisionHandler>());
            var body = dummy.GetComponent<Rigidbody2D>();
            body.constraints = RigidbodyConstraints2D.FreezeAll;
            var target = dummy.GetComponent<EnemyHealth>();
            target.NotifySpawnConfigured();
            target.SetRuntimeMaxHealth(10000);
            target.HitFeedback += (damage, _, _) =>
            {
                DamageDealt += damage;
                target.SetRuntimeMaxHealth(10000);
            };
        }
    }

    private void OnGUI()
    {
        if (!IsCombatReady || leaving || Time.timeScale <= 0 || characters.Station.InputOwner.IsConstructing) return;
        hint ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter };
        hint.fontSize = Mathf.Clamp(Screen.height / 50, 12, 24);
        var text = string.Format(LocalizationService.EnsureExists().Get("range.controls"), DamageDealt);
        GUI.Box(new Rect(0, 0, Screen.width, hint.fontSize * 2), text, hint);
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
        RunStateManager.Instance.BeginFiringRange(character, stage, worldRule, anomaly);
        RunStateManager.Instance.SetLocalTrialRuntimeRoot(combat.transform);
        characters.transform.position = EntryCenter;
        characters.BindScene(hud, rewards);
        enemies.BindScene(characters, area);
        modifiers.BindScene(characters, enemies);
        end.ConfigureLocalTrial(_ => leaving = true);
        DamageDealt = 0;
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
        if (bunkerHud != null && BunkerContext.Instance != null) bunkerHud.SetActive(savedHud);
        if (bunkerCursor != null) bunkerCursor.enabled = savedCursor;
        Time.timeScale = savedScale > 0f ? savedScale : 1f;
        ready = leaving = false;
        entry.Finish();
    }
}
