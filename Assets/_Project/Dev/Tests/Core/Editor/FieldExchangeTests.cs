#if UNITY_EDITOR
using System.Linq;
using NUnit.Framework;
using Subject42.Combat.Telekinetic;
using UnityEngine;

public sealed class FieldExchangeTests
{
    [Test]
    public void OneSpareBecomesTheMissingPartnerAndCanMerge()
    {
        var build = new TelekineticBuild();
        var gun = build.Grant(TelekineticPart.Pistol);
        Assert.That(build.Install(gun, Vector2Int.right));
        var spare = build.Grant(TelekineticPart.DMG);
        var upgraded = build.Grant(TelekineticPart.Shotgun);
        upgraded.Level = 2;
        build.AcknowledgeReserve();
        var quote = build.QuoteExchange();
        Assert.That(quote.Receive, Is.EqualTo(gun.Kind));
        Assert.That(quote.Choices, Is.EqualTo(new[] { spare }));
        Assert.That(quote.TryAccept(build, upgraded), Is.False);
        Assert.That(quote.TryAccept(build, gun), Is.False);
        Assert.That(quote.TryAccept(build, spare), Is.True);
        Assert.That(quote.TryAccept(build, spare), Is.False);
        Assert.That(build.Reserve, Has.Count.EqualTo(2));
        Assert.That(build.Reserve[1], Is.SameAs(upgraded));
        Assert.That(build.HasUnreviewedReservePart, Is.True);
        Assert.That(build.Reserve[0].Id, Is.GreaterThan(upgraded.Id));
        Assert.That(build.Merge(gun, build.Reserve[0]), Is.True);
        Assert.That(gun.Level, Is.EqualTo(2));
        Assert.That(build.ValidateInventory());
    }

    [Test]
    public void StaleQuotesCannotChargeAnInstalledOrUpgradedPartOrAnotherRun()
    {
        var build = new TelekineticBuild();
        var gun = build.Grant(TelekineticPart.Pistol);
        var payment = build.Grant(TelekineticPart.FR);
        var quote = build.QuoteExchange();
        Assert.That(quote.TryAccept(new TelekineticBuild(), payment), Is.False);
        Assert.That(build.Install(payment, Vector2Int.right));
        Assert.That(quote.TryAccept(build, payment), Is.False);
        Assert.That(build.Stow(payment));
        payment.Level = 3;
        Assert.That(quote.TryAccept(build, payment), Is.False);
        payment.Level = 1;
        gun.Level = 2;
        Assert.That(quote.TryAccept(build, payment), Is.False);
        Assert.That(build.Reserve, Is.EquivalentTo(new[] { gun, payment }));
        Assert.That(build.ValidateInventory());
    }

    [Test]
    public void NoTradeForEmptyStockOrExistingPairWithoutAnotherSingleton()
    {
        var build = new TelekineticBuild();
        Assert.That(build.QuoteExchange(), Is.Null);
        build.Grant(TelekineticPart.Shotgun);
        build.Grant(TelekineticPart.Shotgun);
        build.Grant(TelekineticPart.Frame);
        Assert.That(build.QuoteExchange(), Is.Null);
        var module = build.Grant(TelekineticPart.DMG);
        var first = build.QuoteExchange();
        Assert.That(first.Receive, Is.EqualTo(module.Kind));
        Assert.That(first.Choices.All(p => p.Kind == TelekineticPart.Shotgun));
        Assert.That(build.QuoteExchange().Receive, Is.EqualTo(first.Receive));
        Assert.That(build.Reserve.Count, Is.EqualTo(4));
    }
}
#endif
