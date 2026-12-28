using TMPro;
using UnityEngine;

/// <summary>Scene-owned presentation of existing bunker state; owns no progression or balances.</summary>
[DisallowMultipleComponent]
public sealed class BunkerHudView : MonoBehaviour
{
    [SerializeField] private CanvasGroup content;
    [SerializeField] private HudIconNumber gold;
    [SerializeField] private HudIconNumber cores;
    [Tooltip("Add future currency views here only when their existing data source is available.")]
    [SerializeField] private RectTransform currencyContainer;
    [SerializeField] private GameObject objectiveRoot;
    [SerializeField] private TMP_Text objectiveTitle;
    [SerializeField] private TMP_Text objectiveText;
    [SerializeField] private DepthCatalog depths;

    [Header("Bunker scene context")]
    [SerializeField] private BunkerPanelManager panels;
    [SerializeField] private BunkerIntroController intro;
    [SerializeField] private BunkerMinigame[] minigames;

    private BunkerStation exitStation, protocolStation;
    private string directionKey;
    private bool guideToExit, guideToProject;
    private CurrencyManager currency;
    private MetaProgressionManager progression;
    private LocalizationService localization;

    public RectTransform CurrencyContainer => currencyContainer;

    private void OnEnable()
    {
        content.alpha = 0f;
        content.interactable = content.blocksRaycasts = false;
        // ProductionSceneComposition initializes these shared services before scene UI.
        currency = CurrencyManager.Instance;
        progression = MetaProgressionManager.Instance;
        localization = LocalizationService.Instance;
        if (currency == null || progression == null || localization == null)
        {
            Debug.LogError("[BunkerHudView] Bunker composition services are missing.", this);
            enabled = false;
            return;
        }

        if (Application.isPlaying)
        {
            foreach (var station in FindObjectsByType<BunkerStation>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (station.StationType == BunkerStationType.StartRun) exitStation = station;
                if (station.StationType == BunkerStationType.EscapeProtocol) protocolStation = station;
            }
            RefreshMinigames();
        }
        currency.OnGoldUpdated += RefreshGold;
        currency.OnCoresUpdated += RefreshCores;
        progression.ProgressChanged += RefreshObjective;
        localization.LanguageChanged += HandleLanguageChanged;
        RefreshGold(currency.TotalGold);
        RefreshCores(currency.TotalCores);
    }

    private void RefreshMinigames()
    {
        // Rooms can be added independently of the serialized HUD bindings.
        var games = new System.Collections.Generic.List<BunkerMinigame>();
        foreach (var root in gameObject.scene.GetRootGameObjects())
            games.AddRange(root.GetComponentsInChildren<BunkerMinigame>(true));
        minigames = games.ToArray();
    }

    private void OnDisable()
    {
        if (currency != null) currency.OnGoldUpdated -= RefreshGold;
        if (currency != null) currency.OnCoresUpdated -= RefreshCores;
        if (progression != null) progression.ProgressChanged -= RefreshObjective;
        if (localization != null) localization.LanguageChanged -= HandleLanguageChanged;
        content.alpha = 0f;
    }

    private void RefreshGold(int value) => gold.SetValue(value);
    private void RefreshCores(int value)
    {
        cores.SetValue(value);
        RefreshObjective();
    }
    private void HandleLanguageChanged(GameLanguage language) => RefreshObjective();

    private void RefreshObjective()
    {
        string key = depths.GetGlobalObjectiveKey(progression.EscapeAccess);
        bool hasGoal = !string.IsNullOrWhiteSpace(key) && localization.HasKey(key);
        string text = progression.HasEscapeProtocol ? progression.GetEscapeObjectiveText() : hasGoal ? localization.Get(key) : string.Empty;
        objectiveRoot.SetActive(!string.IsNullOrWhiteSpace(text));
        objectiveTitle.text = localization.Get("bunker.hud.objective_title");
        objectiveText.text = text;
        directionKey = null;
        guideToProject = currency.TotalCores > 0 && progression.HasEscapeProtocol &&
            !progression.EscapeProtocolFunded && !progression.EscapeProtocolCompleted;
        guideToExit = !guideToProject && !progression.HasExploredSurface;
    }

    private void Guide()
    {
        var player = PlayerRuntimeReference.CachedPlayer;
        var station = guideToProject ? protocolStation : exitStation;
        if (player == null || station == null || !station.CanInteract) return;
        Vector2 delta = station.transform.position - player.transform.position;
        string key = delta.sqrMagnitude < 5f ? "guide.near" : Mathf.Abs(delta.x) > Mathf.Abs(delta.y)
            ? (delta.x > 0 ? "guide.right" : "guide.left")
            : (delta.y > 0 ? "guide.up" : "guide.down");
        if (directionKey != key)
        {
            directionKey = key;
            objectiveTitle.text = localization.Get(guideToProject ? "guide.terminal" : "guide.exit")
                + "  ·  " + localization.Get(key);
        }

    }

    private void LateUpdate()
    {
        bool visible = Time.timeScale > 0f && !SceneTransitionOverlay.IsTransitioning &&
            (panels == null || !panels.IsAnyPanelOpen) && (intro == null || !intro.IsPlaying);
        if (visible && minigames != null)
            foreach (var game in minigames)
                if (game != null && game.isActiveAndEnabled && game.IsRunning)
                {
                    visible = false;
                    break;
                }
        // Keep the presenter enabled while hidden so modes can restore it and
        // currency/progression events keep the next visible frame up to date.
        if (visible && (guideToExit || guideToProject)) Guide();
        content.alpha = visible ? 1f : 0f;
    }
}
