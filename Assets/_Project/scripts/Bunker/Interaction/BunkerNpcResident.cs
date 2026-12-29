using Subject42.Combat.Telekinetic;
using UnityEngine;

public enum BunkerResidentMilestone { SurfaceCompletion, TrialRecord }

/// <summary>React to the player using the existing unobstructed ambient speech UI, without new menus or progression.</summary>
public sealed class BunkerNpcResident : MonoBehaviour
{
    [SerializeField] private string residentId;
    [SerializeField] private BunkerResidentMilestone milestone;
    [SerializeField, Min(.5f)] private float radius = 2.7f;
    [SerializeField] private SpriteRenderer facingGraphic;
    private bool spokeOnVisit;
    private bool reactedToReturn;
    private float idleReadyAt;
    public string ResidentId => residentId;
    private string Prefix => "bunker.resident." + residentId + ".";
    public bool HasSeenIntro => PlayerPrefs.GetInt(Prefix + "intro", 0) != 0;
    public bool HasSeenProgress => PlayerPrefs.GetInt(Prefix + "progress", 0) != 0;

    private void Update()
    {
        var barks = BunkerAmbientBarks.Instance;
        var player = barks != null ? barks.Player : null;
        if (player == null || !player.gameObject.activeInHierarchy || string.IsNullOrEmpty(residentId)) return;
        var offset = (Vector2)(player.position - transform.position);
        if (offset.sqrMagnitude > radius * radius) { spokeOnVisit = false; return; }
        if (facingGraphic != null && Mathf.Abs(offset.x) > .3f) facingGraphic.flipX = offset.x > 0f;
        if (spokeOnVisit || barks.IsBlocked) return;
        var summary = BunkerContext.Instance?.ReturnSummary;
        bool react = residentId == "iskra" && !reactedToReturn && summary != null;
        string line = react ? RangeReaction(summary) :
            !HasSeenIntro ? "intro" : !HasSeenProgress && ProgressReached() ? "progress" : "idle";
        if (line == "idle" && Time.time < idleReadyAt) return;
        if (!barks.TrySpeak(LocalizationService.EnsureExists().Get("npc." + residentId + "." + line), transform)) return;
        // Do not consume a line when the existing bubble is blocked or another line takes priority.
        if (react) reactedToReturn = true;
        else if (line != "idle") PlayerPrefs.SetInt(Prefix + line, 1);
        spokeOnVisit = true;
        idleReadyAt = Time.time + 45f;
    }

    private static string RangeReaction(RunSummary summary)
    {
        if (summary.EndReason == RunEndReason.PlayerDied)
            return summary.SectorNumber == RunRoute.FinalSector ? "late" : "retry";
        if (summary.EndReason != RunEndReason.Victory) return "home";

        // Victory stats describe installed parts only. A module at III says nothing about its gun.
        var parts = summary.Parts;
        var grades = summary.Grades;
        if (parts != null && grades != null && parts.Length == grades.Length)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (grades[i] != 3) continue;
                switch (parts[i])
                {
                    case TelekineticPart.Pistol: return "pistol";
                    case TelekineticPart.Shotgun: return "shotgun";
                    case TelekineticPart.Sniper: return "sniper";
                }
            }
        }
        return "victory";
    }

    private bool ProgressReached()
    {
        if (milestone == BunkerResidentMilestone.TrialRecord) return TrialProgression.BestSeconds > 0;
        var map = MetaProgressionManager.Instance?.SurfaceMap;
        if (map == null) return false;
        foreach (string sector in map.Definition.StartingSectors)
            if (map.GetStatus(sector) == SurfaceSectorStatus.Completed) return true;
        return false;
    }
}
