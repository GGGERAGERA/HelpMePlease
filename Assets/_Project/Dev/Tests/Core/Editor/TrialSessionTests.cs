#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public sealed class TrialSessionTests
{
    [Test] public void WavesAndFinishRespectElapsedTimeAndLatchOnce()
    {
        var trial = new TrialSession();
        trial.Advance(29.5f);
        Assert.That(trial.Elapsed, Is.EqualTo(29.5f));
        Assert.That(trial.Wave, Is.Zero);
        trial.Advance(.5f);
        Assert.That(trial.Wave, Is.EqualTo(1));
        trial.Advance(0f); // paused clock cannot advance
        Assert.That(trial.Elapsed, Is.EqualTo(30f));
        trial.Advance(30);
        Assert.That(trial.Wave, Is.EqualTo(2));
        trial.Advance(100);
        Assert.That(trial.Elapsed, Is.EqualTo(90));
        Assert.That(trial.Result?.Reason, Is.EqualTo(TrialEndReason.Completed));
        Assert.That(trial.Finish(TrialEndReason.Died).Reason, Is.EqualTo(TrialEndReason.Completed));
        Assert.That(trial.Result?.SurvivedSeconds, Is.EqualTo(90));
    }

    [Test] public void DeathPaysOnlyNewMilestonesAndCancelCannotFarmWallet()
    {
        PlayerPrefs.BeginSandbox(true);
        var root = new GameObject("Trial wallet fixture");
        try
        {
            var wallet = root.AddComponent<CurrencyManager>();
            wallet.AddGoldExact(50);
            TrialResult Finish(int seconds, TrialEndReason reason)
            { var trial = new TrialSession(); trial.Advance(seconds); return trial.Finish(reason); }
            var first = Finish(37, TrialEndReason.Died);
            Assert.That(TrialProgression.TrySettle(first, wallet, out var paid), Is.True);
            Assert.That(paid.Gold, Is.EqualTo(10)); Assert.That(paid.BestSeconds, Is.EqualTo(37));
            Assert.That(wallet.TotalGold, Is.EqualTo(60)); Assert.That(PlayerPrefs.GetInt("TOTAL_GOLD"), Is.EqualTo(60));
            Assert.That(TrialProgression.TrySettle(first, wallet, out var repeat), Is.True);
            Assert.That(repeat.Gold, Is.Zero); Assert.That(repeat.NewRecord, Is.False);
            Assert.That(TrialProgression.TrySettle(Finish(89,TrialEndReason.Cancelled), wallet, out var cancel), Is.True);
            Assert.That(cancel.Gold, Is.Zero); Assert.That(TrialProgression.BestSeconds, Is.EqualTo(37));
            Assert.That(TrialProgression.TrySettle(Finish(65,TrialEndReason.Died), wallet, out var next), Is.True);
            Assert.That(next.Gold, Is.EqualTo(10));
            Assert.That(TrialProgression.TrySettle(Finish(90,TrialEndReason.Completed), wallet, out var full), Is.True);
            Assert.That(full.Gold, Is.EqualTo(10)); Assert.That(wallet.TotalGold, Is.EqualTo(80));
            Assert.That(PlayerPrefs.GetInt(TrialProgression.BestKey), Is.EqualTo(90));
            Assert.That(TrialProgression.TrySettle(Finish(90,TrialEndReason.Completed), wallet, out var replay), Is.True);
            Assert.That(replay.Gold, Is.Zero); Assert.That(wallet.TotalGold, Is.EqualTo(80));
            Assert.That(wallet.TotalCores, Is.Zero);
        }
        finally { Object.DestroyImmediate(root); PlayerPrefs.EndSandbox(); }
    }

    [Test] public void OverflowDoesNotCommitBestTimeWithoutItsGold()
    {
        PlayerPrefs.BeginSandbox(true);
        var root = new GameObject("Trial overflow fixture");
        try
        {
            var wallet = root.AddComponent<CurrencyManager>(); wallet.AddGoldExact(int.MaxValue);
            var trial = new TrialSession(); trial.Advance(35); var result = trial.Finish(TrialEndReason.Died);
            Assert.That(TrialProgression.TrySettle(result,wallet,out _), Is.False);
            Assert.That(TrialProgression.BestSeconds, Is.Zero);
            Assert.That(wallet.TryChangeGoldExact(-100,()=>{}), Is.True);
            Assert.That(TrialProgression.TrySettle(result,wallet,out var paid), Is.True);
            Assert.That(paid.Gold, Is.EqualTo(10)); Assert.That(TrialProgression.BestSeconds, Is.EqualTo(35));
        }
        finally { Object.DestroyImmediate(root); PlayerPrefs.EndSandbox(); }
    }
}
#endif
