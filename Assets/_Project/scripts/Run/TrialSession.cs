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

// Read-only compatibility for residents who remember the retired timed challenge.
public static class TrialProgression
{
    public const string BestKey = "BUNKER_TRIAL_BEST_SECONDS_V1";
    public static int BestSeconds => UnityEngine.Mathf.Clamp(PlayerPrefs.GetInt(BestKey, 0), 0, 90);
}