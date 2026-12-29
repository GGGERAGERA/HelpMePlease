using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEngine;

// A scene-owned, voluntary trade. The run owns consumption, the build owns inventory.
public sealed class FieldExchange : MonoBehaviour
{
    internal static readonly Color Accent = new Color32(105, 247, 151, 255);
    private RunStateManager run;
    private Transform player;
    private OrbitalStationRuntime station;
    private int runId;
    private float resumeScale;
    private TelekineticBuild.ExchangeOffer offer;
    private int selected;
    private FieldExchangeView view;
    private bool inReach;
    public bool IsOpen => offer != null;
    public TelekineticItem Payment => offer?.Choices[selected];
    public TelekineticPart Receive => offer.Receive;

    internal void Initialize(RunStateManager owner, Transform actor)
    {
        run = owner;
        runId = run.RunId;
        player = actor;
        view = new FieldExchangeView(transform);
    }

    private bool InRange => player && ((Vector2)(player.position - transform.position)).sqrMagnitude <= 2.4f * 2.4f;
    private bool Available => run && run.IsActiveRun(runId) && run.CanExchange &&
        RunFlowController.Instance && RunFlowController.Instance.Phase == RunPhase.NormalSector &&
        !SceneTransitionOverlay.IsTransitioning && !WorldLootRewardReel.IsActive &&
        station && station.IsInitialized && !station.Owner.IsDead && station.Rig &&
        station.InputOwner.IsIdle && station.InputOwner.IsRewardQueueIdle;

    private void Update()
    {
        if (IsOpen)
        {
            if (!InRange || !Available || Time.timeScale != 0f) Cancel();
            return;
        }
        inReach = InRange;
        if (!inReach) return;
        if (!station) station = player.GetComponentInChildren<OrbitalStationRuntime>();
        inReach = Available && station.InputOwner.CanOpenConstructor;
        if (inReach && Input.GetKeyDown(KeyCode.E)) TryOpen();
    }

    public bool TryOpen()
    {
        if (!isActiveAndEnabled || IsOpen || !InRange || !Available || !station.InputOwner.CanOpenConstructor)
            return false;
        offer = station.Rig.Build.QuoteExchange();
        if (offer == null)
        {
            view.ShowUnavailable();
            return false;
        }
        station.InputOwner.PrepareForExternalPause();
        resumeScale = Time.timeScale;
        Time.timeScale = 0f;
        selected = 0;
        return true;
    }

    public void Cancel()
    {
        if (!IsOpen) return;
        offer = null;
        if (Time.timeScale == 0f && run && run.IsActiveRun(runId) && !SceneTransitionOverlay.IsTransitioning &&
            station && station.InputOwner && station.InputOwner.IsRewardQueueIdle)
            Time.timeScale = resumeScale;
    }

    public bool Accept()
    {
        if (!IsOpen) return false;
        bool accepted = InRange && Available && Time.timeScale == 0f && run.TryExchange(runId, offer, Payment);
        Cancel();
        if (accepted)
        {
            gameObject.SetActive(false);
            AudioService.Instance?.PlayAt(AudioCueId.ModuleInstall, transform.position);
        }
        return accepted;
    }

    private void OnGUI()
    {
        if (!inReach || !station || !station.IsInitialized) return;
        if (!IsOpen)
        {
            if (Time.timeScale > 0) view.DrawPrompt();
            return;
        }
        switch (view.Draw(station.Rig, offer, selected))
        {
            case FieldExchangeView.Action.Back: Cancel(); break;
            case FieldExchangeView.Action.Accept: Accept(); break;
            case FieldExchangeView.Action.Next: selected = (selected + 1) % offer.Choices.Count; break;
            case FieldExchangeView.Action.Previous: selected = (selected + offer.Choices.Count - 1) % offer.Choices.Count; break;
        }
    }

    private void OnDisable() => Cancel();
    private void OnDestroy() => view?.Dispose();
}
