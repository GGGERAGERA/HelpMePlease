using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Displays the run snapshot in an authored death window; flow remains with GameOverManager.</summary>
public sealed class DeathResultPresentation : MonoBehaviour
{

    [SerializeField] private RectTransform window;
    [SerializeField] private Image backdrop;
    [SerializeField] private Image portrait;
    [SerializeField] private TextMeshProUGUI subjectName;
    [SerializeField] private TextMeshProUGUI sector;
    [SerializeField] private TextMeshProUGUI time;
    [SerializeField] private TextMeshProUGUI kills;
    [SerializeField] private TextMeshProUGUI level;
    [SerializeField] private TextMeshProUGUI gold;
    [SerializeField] private LocalizedText stationLabel;
    [SerializeField] private LocalizedText ringsLabel;
    [SerializeField] private LocalizedText coreLabel;
    [SerializeField] private TextMeshProUGUI rings;
    [SerializeField] private TextMeshProUGUI modules;
    [SerializeField] private TextMeshProUGUI core;
    [SerializeField] private TextMeshProUGUI comment;
    [SerializeField] private Button restartButton;
    [SerializeField] private Button bunkerButton;
    [SerializeField] private Image windowImage;
    [SerializeField] private RectTransform rootCanvasRect;
    [SerializeField] private Canvas modalCanvas;
    [SerializeField] private GraphicRaycaster modalRaycaster;
    [SerializeField] private ExpeditionCoreSummaryView coreRewards;

    private RunSummary displayedSummary;
    private CharacterData subject;
    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
    }
    private void RefreshLanguage(GameLanguage language)
    {
        if (!viewValid || displayedSummary == null) return;
        if (subject != null) subjectName.text = $"{subject.LocalizedName.ToUpperInvariant()}   /   {(int)subject.Id:00}";
        sector.text = displayedSummary.IsTrial ? string.Format(LocalizationService.EnsureExists().Get("trial.death.wave"), Mathf.Min(3, (int)displayedSummary.RunTime / TrialSession.WaveDuration + 1)) : displayedSummary.SectorNumber == RunRoute.TutorialSector ? LocalizationService.EnsureExists().Get("run.tutorialSectorLabel") : string.Format(LocalizationService.EnsureExists().Get("hud.sector"),
            Mathf.Clamp(displayedSummary.SectorNumber, 1, RunRoute.TotalSectors), RunRoute.TotalSectors);
        comment.text = AICommentGenerator.GetComment(false);
    }
    private bool viewValid;
    private Vector2 fittedCanvasSize;

    private void Awake()
    {
        viewValid = window != null && backdrop != null && windowImage != null &&
            rootCanvasRect != null && modalCanvas != null && modalRaycaster != null && coreRewards != null &&
            portrait != null && subjectName != null && sector != null && time != null && kills != null && level != null && gold != null &&
            stationLabel != null && ringsLabel != null && coreLabel != null &&
            rings != null && modules != null && core != null && comment != null &&
            restartButton != null && bunkerButton != null;
        if (!viewValid)
        {
            Debug.LogError("[DeathResultPresentation] Authored result references are missing.", this);
            enabled = false;
            return;
        }
        restartButton.onClick.AddListener(Restart);
        bunkerButton.onClick.AddListener(ReturnToBunker);
    }

    public void Show(RunSummary summary, string commentText)
    {
        if (!viewValid || summary == null) return;
        displayedSummary = summary;
        modalCanvas.enabled = true;
        modalRaycaster.enabled = true;
        int topOrder = 0;
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            if (canvas != modalCanvas && canvas.isActiveAndEnabled)
                topOrder = Mathf.Max(topOrder, canvas.sortingOrder);
        // Reserve the top UI order for the software cursor.
        modalCanvas.sortingOrder = Mathf.Min(short.MaxValue - 1, topOrder + 1);
        window.gameObject.SetActive(true);
        window.SetAsLastSibling();
        subject = RunStateManager.Instance?.SelectedCharacter;
        portrait.gameObject.SetActive(subject != null);
        if (subject != null) portrait.sprite = subject.GameplayIcon;
        RefreshLanguage(LocalizationService.EnsureExists().CurrentLanguage);
        int seconds = Mathf.Max(0, Mathf.FloorToInt(summary.RunTime));
        time.text = $"{seconds / 60:00}:{seconds % 60:00}";
        kills.text = summary.Kills.ToString();
        level.text = summary.PlayerLevel.ToString();
        gold.text = summary.GoldEarned.ToString();
        bool grid = summary.GridSize > 0;
        stationLabel.SetKey(grid ? "result.rig" : "result.orbital");
        ringsLabel.SetKey(grid ? "result.weapons" : "result.rings");
        bool permanentGrid = summary.GridUnlockedCells > 0;
        coreLabel.SetKey(permanentGrid ? "result.gridCells" : grid ? "result.grid" : "result.core");
        rings.text = (grid ? summary.InstalledWeapons : summary.OrbitalRingCount).ToString();
        modules.text = summary.OrbitalModuleCount.ToString();
        core.text = permanentGrid ? $"{summary.GridUnlockedCells}/{summary.GridSize * summary.GridSize - 1}"
            : grid ? $"{summary.GridSize}×{summary.GridSize}" : "0";
        coreRewards.Show(summary.Cores);
        FitToCanvas();
    }

    private void LateUpdate()
    {
        if (viewValid && window.gameObject.activeSelf && rootCanvasRect.rect.size != fittedCanvasSize) FitToCanvas();
    }

    private void FitToCanvas()
    {
        Vector2 available = rootCanvasRect.rect.size;
        fittedCanvasSize = available;
        Vector2 design = window.rect.size;
        window.localScale = Vector3.one * Mathf.Min(available.x / design.x, available.y / design.y);
    }

    // Delegate unchanged to the production flow, including its duplicate-click guards.
    private static void Restart() => GameOverManager.Instance?.RestartGame();
    private static void ReturnToBunker() => GameOverManager.Instance?.MainMenu();

    private void OnDestroy()
    {
        if (restartButton != null) restartButton.onClick.RemoveListener(Restart);
        if (bunkerButton != null) bunkerButton.onClick.RemoveListener(ReturnToBunker);
    }
}
