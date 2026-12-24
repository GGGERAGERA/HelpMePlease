using UnityEngine;

/// <summary>
/// Switches artist-authored room objects and station access. It never creates visuals.
/// </summary>
public sealed class BunkerRoomAccess : MonoBehaviour
{
    [SerializeField] private BunkerRoomId roomId;
    [SerializeField] private GameObject openDoorVisual;
    [SerializeField] private GameObject closedDoorVisual;
    [SerializeField] private GameObject closedFog;
    [SerializeField] private BunkerStation[] stations;
    [SerializeField] private bool defaultUnlocked;
    [SerializeField] private BunkerGateVisual gate;
    [SerializeField] private MonoBehaviour[] optionalInteractions;
    [SerializeField] private bool unlockAfterSurfaceAttempt;

    [SerializeField, HideInInspector] private GameObject legacyStationsRoot;

    private bool unlocked;

    public BunkerRoomId RoomId => roomId;
    public bool Unlocked => unlocked;
    public bool DefaultUnlocked => defaultUnlocked;
    public event System.Action AvailabilityChanged;

    private void Awake()
    {
        CacheLegacyStations();
        ResetToDefault();
    }

    private void Start()
    {
        if (unlockAfterSurfaceAttempt)
            SetUnlocked(defaultUnlocked || MetaProgressionManager.Instance?.HasExploredSurface == true ||
                PlayerPrefs.GetInt(MetaProgressionManager.FirstSurfaceReturnKey, 0) != 0);
    }

    private void OnEnable()
    {
        ApplyState();
        AvailabilityChanged?.Invoke();
    }

    private void OnDisable() => AvailabilityChanged?.Invoke();

    public void SetUnlocked(bool value)
    {
        bool changed = unlocked != value;
        unlocked = value;
        ApplyState();
        if (changed) AvailabilityChanged?.Invoke();
    }

    public void ResetToDefault() => SetUnlocked(defaultUnlocked);

    [ContextMenu("Room/Debug Open")]
    private void DebugOpenRoom() => SetUnlocked(true);

    [ContextMenu("Room/Debug Close")]
    private void DebugCloseRoom() => SetUnlocked(false);

    [ContextMenu("Room/Reset Default")]
    private void DebugResetRoom() => ResetToDefault();

    private void ApplyState()
    {
        SetActive(openDoorVisual, unlocked);
        SetActive(closedDoorVisual, !unlocked);
        SetActive(closedFog, !unlocked);
        if (gate != null) gate.SetUnlocked(unlocked);
        if (optionalInteractions != null)
            foreach (var behaviour in optionalInteractions)
                if (behaviour != null) behaviour.enabled = unlocked;

        if (stations == null)
            return;

        for (int i = 0; i < stations.Length; i++)
            stations[i]?.SetInteractionEnabled(unlocked);
    }

    private void CacheLegacyStations()
    {
        if ((stations != null && stations.Length > 0) || legacyStationsRoot == null)
            return;

        stations = legacyStationsRoot.GetComponentsInChildren<BunkerStation>(true);
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active)
            target.SetActive(active);
    }
}
