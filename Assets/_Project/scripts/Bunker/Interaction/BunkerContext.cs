using UnityEngine;

public sealed class BunkerContext : MonoBehaviour
{
    public static BunkerContext Instance { get; private set; }

    [field: SerializeField] public BunkerPanelManager Panels { get; private set; }
    [field: SerializeField] public BunkerNotificationManager Notifications { get; private set; }
    [field: SerializeField] public BunkerEventManager Events { get; private set; }
    [field: SerializeField] public BunkerRunStarter RunStarter { get; private set; }
    [field: SerializeField] public BunkerStationProgressionService StationProgression { get; private set; }
    [SerializeField] private BunkerPlayerLoadoutController playerLoadout;

    // Scene-local, shared with residents only after the results UI has received its copy.
    internal RunSummary ReturnSummary;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        StationProgression = BunkerStationProgressionService.Instance ?? StationProgression;
        if (StationProgression == null || playerLoadout == null)
        {
            Debug.LogError("[BunkerContext] Authored progression/loadout components are missing.", this);
            enabled = false;
            return;
        }

    }
}
