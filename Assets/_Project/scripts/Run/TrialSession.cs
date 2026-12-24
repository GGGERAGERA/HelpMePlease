using System;

public enum TrialEntryPhase { Ready, Countdown, Running, AwaitExit }

// State contract for the physical doorway. No combat or scene dependencies.
public sealed class TrialEntryState
{
    public const float Duration = 3f;
    public TrialEntryPhase Phase { get; private set; }
    public float Remaining { get; private set; }
    private bool inside;

    public void Enter()
    {
        inside = true;
        if (Phase != TrialEntryPhase.Ready) return;
        Remaining = Duration;
        Phase = TrialEntryPhase.Countdown;
    }

    public void Leave()
    {
        inside = false;
        if (Phase is not (TrialEntryPhase.Countdown or TrialEntryPhase.AwaitExit)) return;
        Remaining = 0f;
        Phase = TrialEntryPhase.Ready;
    }

    // Returns true exactly once when crossing the countdown boundary.
    public bool Advance(float dt)
    {
        if (Phase != TrialEntryPhase.Countdown || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return false;
        Remaining = Math.Max(0f, Remaining - dt);
        if (Remaining > 0f) return false;
        Phase = TrialEntryPhase.Running;
        return true;
    }

    public void Finish()
    {
        if (Phase != TrialEntryPhase.Running) return;
        Phase = inside ? TrialEntryPhase.AwaitExit : TrialEntryPhase.Ready;
    }
}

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
