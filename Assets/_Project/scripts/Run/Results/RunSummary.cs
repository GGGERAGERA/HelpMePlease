using System;

[Serializable]
public sealed class RunSummary
{
    public RunEndReason EndReason;
    public int CompletedLevels;
    public int Kills;
    public float EnemyDamage;
    public Subject42.Combat.Telekinetic.TelekineticPart[] Parts;
    public int[] Grades;
    public float RunTime;
    public int GoldEarned;
    public int SectorNumber;
    public int PlayerLevel = 1;
    public int GridSize;
    public int GridUnlockedCells; // Zero denotes a legacy square grid.
    public int InstalledWeapons;
    public int OrbitalRingCount;
    public int OrbitalModuleCount;
    public ExpeditionCoreRewards Cores;
    public bool EscapeProtocolCompleted;
    public bool IsTrial;
    public int TrialBestSeconds;
    public bool TrialNewRecord;
    public string[] OpenedSurfaceSectors = Array.Empty<string>();

    public RunSummary(
        RunEndReason endReason,
        int completedLevels,
        int kills,
        float runTime,
        int goldEarned)
    {
        EndReason = endReason;
        CompletedLevels = completedLevels;
        Kills = kills;
        RunTime = runTime;
        GoldEarned = goldEarned;
    }
}
