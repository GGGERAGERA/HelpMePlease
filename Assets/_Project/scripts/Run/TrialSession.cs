using System;

public enum TrialEndReason { Completed, Died, Cancelled }

public readonly struct TrialResult
{
    public readonly TrialEndReason Reason;
    public readonly int SurvivedSeconds;
    internal TrialResult(TrialEndReason reason, int survivedSeconds) { Reason = reason; SurvivedSeconds = survivedSeconds; }
}

// Trial clock independent from surface progression.
public sealed class TrialSession
{
    public const int Duration = 90;
    public const int WaveDuration = 30;
    public float Elapsed { get; private set; }
    public int Wave => Math.Min(2, (int)Elapsed / WaveDuration);
    public TrialResult? Result { get; private set; }
    public void Advance(float dt)
    {
        if (Result.HasValue || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return;
        Elapsed = Math.Min(Duration, Elapsed + dt);
        if (Elapsed >= Duration) Finish(TrialEndReason.Completed);
    }
    public TrialResult Finish(TrialEndReason reason)
    {
        if (Result.HasValue) return Result.Value;
        if (reason == TrialEndReason.Completed && Elapsed < Duration)
            throw new InvalidOperationException("Trial is not complete.");
        Result = new TrialResult(reason, (int)Elapsed);
        return Result.Value;
    }
}

public readonly struct TrialSettlement
{
    public readonly int BestSeconds, Gold;
    public readonly bool NewRecord;
    internal TrialSettlement(int bestSeconds, int gold, bool newRecord) { BestSeconds = bestSeconds; Gold = gold; NewRecord = newRecord; }
}

public static class TrialProgression
{
    public const string BestKey = "BUNKER_TRIAL_BEST_SECONDS_V1";
    public const int GoldPerMilestone = 10;
    public static int BestSeconds => UnityEngine.Mathf.Clamp(PlayerPrefs.GetInt(BestKey, 0), 0, TrialSession.Duration);
    public static bool TrySettle(TrialResult result, CurrencyManager wallet, out TrialSettlement settlement)
    {
        int best = BestSeconds;
        settlement = new TrialSettlement(best, 0, false);
        if (result.Reason == TrialEndReason.Cancelled || result.SurvivedSeconds <= best) return true;
        if (wallet == null) return false;
        int newBest = Math.Min(TrialSession.Duration, result.SurvivedSeconds);
        int delta = (newBest / TrialSession.WaveDuration - best / TrialSession.WaveDuration) * GoldPerMilestone;
        if (!wallet.TryChangeGoldExact(delta, () => PlayerPrefs.SetInt(BestKey, newBest))) return false;
        settlement = new TrialSettlement(newBest, delta, true);
        return true;
    }
}
