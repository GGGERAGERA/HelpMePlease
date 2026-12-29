using UnityEngine;

public class RunStatsManager : MonoBehaviour
{
    public static RunStatsManager Instance;
    public event System.Action RewardRelevantStatsChanged;

    public int Kills { get; private set; }
    public float KillRewardUnits { get; private set; }
    public float RunTime { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Update() => AdvanceClock(Time.deltaTime);

    private void AdvanceClock(float seconds)
    {
        var run = RunStateManager.Instance;
        float carried = run?.AccumulatedRunTime ?? 0f;
        int previous = RunRewardCalculator.WholeMinutes(carried + RunTime);
        RunTime += seconds;
        if (RunRewardCalculator.WholeMinutes(carried + RunTime) != previous)
            NotifyProgress();
        else if (run?.Expedition?.HasPendingReward == true)
            run.RefreshExpeditionProgress();
    }

    public void AddKill()
    {
        AddKill(1f);
    }

    public void AddKill(float rewardMultiplier)
    {
        Kills++;
        KillRewardUnits += Mathf.Max(1f, rewardMultiplier);
        NotifyProgress();
    }

    // Location completion is handled by RunStateManager at the sector exit.
    private void NotifyProgress()
    {
        RunStateManager.Instance?.RefreshExpeditionProgress();
        RewardRelevantStatsChanged?.Invoke();
    }
}
