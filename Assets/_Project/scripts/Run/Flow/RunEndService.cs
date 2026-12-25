using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class RunEndService : MonoBehaviour
{
    public static RunEndService Instance { get; private set; }

    public const string BunkerSceneName = "MainMenu";

    private bool isEndingRun;
    private int runId;
    private System.Action<RunSummary> localTrialSettled;
    public bool IsLocalTrial => localTrialSettled != null && RunStateManager.Instance?.IsTrialRun == true;
    // Local trial uses the same settlement path as a surface run, but the owner remains in the bunker.
    public void ConfigureLocalTrial(System.Action<RunSummary> settled)
    {
        if (settled == null || RunStateManager.Instance?.IsTrialRun != true)
            throw new System.InvalidOperationException("Local settlement requires a trial and an owner.");
        localTrialSettled = settled;
        runId = RunStateManager.Instance.RunId;
    }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal void DebugBindRun(int id) => runId = id;
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        runId = RunStateManager.Instance != null ? RunStateManager.Instance.RunId : 0;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void ReturnToBunker()
    {
        EndRun(RunEndReason.ReturnedToBunker);
    }

    public void EndRunAfterDeath()
    {
        EndRun(RunEndReason.PlayerDied);
    }

    public void CompleteTrial()
    {
        if (RunStateManager.Instance?.Trial?.Result?.Reason != TrialEndReason.Completed) return;
        EndRun(RunEndReason.TrialCompleted);
    }

    public void CompleteRunVictory()
    {
        if (isEndingRun || !SceneTransitionOverlay.CanLoad(BunkerSceneName))
            return;

        RunStateManager runState = RunStateManager.EnsureExists();
        RunSector sector = runState.CurrentSector;

        if (sector == null || !RunRoute.IsFinalSector(sector.SectorNumber) ||
            RunFlowController.Instance == null || !RunFlowController.Instance.IsVictoryConfirmed || !runState.FinalObjectiveSatisfied)
        {
            Debug.LogError(
                $"[RunEndService] Victory requires CurrentSector " +
                $"{RunRoute.FinalSector} and a confirmed final boss death."
            );
            return;
        }

        EndRun(RunEndReason.Victory);
    }

    private void EndRun(RunEndReason reason)
    {
        if (isEndingRun) return;
        var runState = RunStateManager.Instance;
        if (runState == null || !runState.IsActiveRun(runId)) return;
        if (IsLocalTrial)
        {
            isEndingRun = true;
            var summary = runState.EndRun(reason, runId);
            localTrialSettled.Invoke(summary);
            return;
        }
        if (!SceneTransitionOverlay.CanLoad(BunkerSceneName)) return;

        SceneTransitionOverlay.Load(BunkerSceneName, () =>
        {
            isEndingRun = true;
            RunSummary summary = runState.EndRun(reason, runId);

            Debug.Log(
                $"[RunEndService] Returning to bunker. " +
                $"Gold earned: {summary?.GoldEarned ?? 0}"
            );

        });
    }

    public void RestartRun(RunEndReason reason)
    {
        if (IsLocalTrial) { EndRun(reason); return; }
        if (RunStateManager.Instance is { CanRetryCurrentRun: false }) { EndRun(reason); return; }
        var runState = RunStateManager.Instance;
        string scene = SceneManager.GetActiveScene().name;
        if (isEndingRun || runState == null || !runState.IsActiveRun(runId) ||
            !SceneTransitionOverlay.CanLoad(scene)) return;
        SceneTransitionOverlay.Load(scene, () =>
        {
            isEndingRun = true;
            runState.RestartRun(reason, runId);
        });
    }

    // Recovery can be offered after the gameplay scene has already unloaded.
    public static void RecoverToBunker()
    {
        var runState = RunStateManager.Instance;
        int expectedRunId = runState != null ? runState.RunId : 0;
        SceneTransitionOverlay.Load(BunkerSceneName,
            () => runState?.EndRun(RunEndReason.ReturnedToBunker, expectedRunId));
    }
}
