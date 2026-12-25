#if UNITY_EDITOR
using NUnit.Framework;
using Subject42.Combat.Telekinetic;

public sealed class ConstructorHudFeedbackTests
{
    [Test]
    public void NewPartsAskForAttentionUntilConstructorIsReviewed()
    {
        var build = new TelekineticBuild();
        Assert.That(build.HasUnreviewedReservePart, Is.False);
        build.Grant(TelekineticPart.Pistol);
        Assert.That(build.HasUnreviewedReservePart, Is.True);
        build.AcknowledgeReserve();
        Assert.That(build.HasUnreviewedReservePart, Is.False);
        build.Grant(TelekineticPart.FR);
        Assert.That(build.HasUnreviewedReservePart, Is.True);
        build.AcknowledgeReserve();
        build.Grant(TelekineticPart.Frame);
        Assert.That(build.HasUnreviewedReservePart, Is.False);
        Assert.That(new TelekineticBuild().HasUnreviewedReservePart, Is.False);
    }
}
#endif