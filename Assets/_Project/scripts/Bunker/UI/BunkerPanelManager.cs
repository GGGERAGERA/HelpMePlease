using UnityEngine;

public sealed class BunkerPanelManager : MonoBehaviour
{
    [Header("Navigation")]
    [SerializeField] private SelectionPanelController selectionPanelController;
    [SerializeField] private BunkerSelectionSourceHub selectionSources;
    [SerializeField] private GameObject mapPanel;
    [SerializeField] private EscapeProtocolView escapeProtocolPanel;
    [SerializeField] private SurfaceMapView surfaceMapPanel;

    [Header("Panel UI")]
    [SerializeField] private AudioSettingsPanel audioSettingsPanel;
    [SerializeField] private BunkerOrbitalSlotPanel orbitalSlotPanel;
    [SerializeField] private BunkerMissionPanel missionPanel;
    [SerializeField] private BunkerTrialPanel trialPanel;

    private ArcadeMinigame activeArcade;

    [Header("Run")]
    [SerializeField] private BunkerRunStarter runStarter;

    public bool IsAnyPanelOpen =>
        (activeArcade != null && activeArcade.IsOpen) ||
        (missionPanel != null && missionPanel.IsOpen) ||
        (trialPanel != null && trialPanel.IsOpen) ||
        (surfaceMapPanel != null && surfaceMapPanel.gameObject.activeInHierarchy) ||
        (escapeProtocolPanel != null && escapeProtocolPanel.gameObject.activeInHierarchy) ||
        (orbitalSlotPanel != null && orbitalSlotPanel.IsOpen) ||
        (selectionPanelController != null && selectionPanelController.IsOpen) ||
        (mapPanel != null && mapPanel.activeInHierarchy) ||
        (audioSettingsPanel != null && audioSettingsPanel.IsOpen);

    private void Awake()
    {
        // MainMenu is artist-authored with the shared selection root active.
        // Close it before the first cursor Update so IsAnyPanelOpen cannot
        // disable the entire bunker interaction pipeline on scene load.
        selectionPanelController?.Hide();
        escapeProtocolPanel?.gameObject.SetActive(false);
        surfaceMapPanel?.gameObject.SetActive(false);
        missionPanel?.Hide();
        trialPanel?.Hide();
    }

    public bool TryCloseForEscape()
    {
        if (audioSettingsPanel != null && audioSettingsPanel.IsOpen)
        {
            audioSettingsPanel.Close();
            return true;
        }
        if (!IsAnyPanelOpen) return false;
        CloseAll();
        return true;
    }

    public void OpenEscapeProtocol()
    {
        CloseAll(false);
        escapeProtocolPanel.Show(MetaProgressionManager.EnsureExists().EscapeAccess, runStarter.Depths);
    }

    public void OpenDepthSelect(Transform transitionTarget)
    {
        CloseAll(false);
        if (TutorialController.NeedsTutorial && trialPanel != null)
        {
            trialPanel.ShowTutorialOffer(() => runStarter.StartTraining(), () =>
            {
                TutorialController.MarkSkipped();
                OpenDepthSelect(transitionTarget);
            });
            return;
        }
        if (surfaceMapPanel != null)
        {
            surfaceMapPanel.ShowRoute(runStarter, this, transitionTarget);
            return;
        }
        escapeProtocolPanel.ShowDepthSelect(
            MetaProgressionManager.EnsureExists().EscapeAccess, runStarter.Depths, this, transitionTarget);
    }

    public void OpenCharacterSelection()
    {
        if (!TryGetSelectionController(out SelectionPanelController controller))
            return;

        CloseAll(false);
        controller.ShowSelection(selectionSources?.Characters, this);
    }

    public void OpenWeaponSelection()
    {
        if (!TryGetSelectionController(out SelectionPanelController controller))
            return;

        CloseAll(false);
        controller.ShowSelection(selectionSources?.Weapons, this);
    }

    public void OpenMap()
    {
        CloseAll(false);

        if (mapPanel == null)
        {
            Debug.LogError("[BunkerPanelManager] MapPanel is not assigned.", this);
            return;
        }

        mapPanel.SetActive(true);
    }

    public void OpenUpgrade()
    {
        if (!TryGetSelectionController(out SelectionPanelController controller))
            return;

        CloseAll(false);
        controller.ShowSelection(selectionSources?.Upgrades, this);
    }

    public void OpenAnomalyStabilizers()
    {
        if (!TryGetSelectionController(out SelectionPanelController controller))
            return;

        CloseAll(false);
        controller.ShowSelection(selectionSources?.Anomalies, this);
    }

    public void CloseAll()
    {
        CloseAll(true);
    }

    public void CloseAll(bool playSound)
    {
        activeArcade?.Close();
        orbitalSlotPanel?.Hide();
        selectionPanelController?.Hide();
        escapeProtocolPanel?.gameObject.SetActive(false);
        surfaceMapPanel?.gameObject.SetActive(false);
        missionPanel?.Hide();
        trialPanel?.Hide();

        if (mapPanel != null)
            mapPanel.SetActive(false);

        if (audioSettingsPanel != null && audioSettingsPanel.IsOpen)
            audioSettingsPanel.Close();
    }

    public bool TryOpenArcade(ArcadeMinigame game)
    {
        if (game == null || activeArcade != null || SceneTransitionOverlay.IsTransitioning) return false;
        CloseAll(false);
        activeArcade = game;
        return true;
    }

    public void ReleaseArcade(ArcadeMinigame game)
    {
        if (activeArcade == game) activeArcade = null;
    }

    public void CloseArcadeForTransition() => activeArcade?.Close();

    public void OpenTrial()
    {
        if (trialPanel == null) return;
        CloseAll(false); trialPanel.Show();
    }

    public void OpenMission(MissionProvider provider)
    {
        if(missionPanel==null) { Debug.LogError("Bunker mission panel is not configured.",this); return; }
        CloseAll(false); missionPanel.Show(provider);
    }

    public void OpenOrbitalSlot()
    {
        CloseAll(false);
        orbitalSlotPanel.Show();
    }

    public void OpenSettings()
    {
        if (audioSettingsPanel == null)
        {
            Debug.LogWarning("[BunkerPanelManager] AudioSettingsPanel is not assigned.", this);
            return;
        }
        audioSettingsPanel.Open();
    }

    public void StartRun(Transform transitionTarget, int depthId)
    {
        if (runStarter == null)
        {
            Debug.LogError("[BunkerPanelManager] BunkerRunStarter is not assigned.", this);
            return;
        }

        if (depthId == DepthCatalog.SurfaceId)
        {
            if (surfaceMapPanel == null) return;
            OpenDepthSelect(transitionTarget);
            return;
        }
        runStarter.StartRun(transitionTarget, depthId);
    }

    private bool TryGetSelectionController(out SelectionPanelController controller)
    {
        controller = selectionPanelController;

        if (controller != null)
            return true;

        Debug.LogError("[BunkerPanelManager] SelectionPanelController is not assigned.", this);
        return false;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (selectionPanelController == null)
            Debug.LogWarning("[BunkerPanelManager] SelectionPanelController is not assigned.", this);

        if (selectionSources == null)
            Debug.LogWarning("[BunkerPanelManager] Selection sources are not assigned.", this);
    }
#endif
}
