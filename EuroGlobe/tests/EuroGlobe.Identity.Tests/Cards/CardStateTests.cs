using EuroGlobe.Identity.Cards;

namespace EuroGlobe.Identity.Tests.Cards;

public sealed class CardStateTests
{
    private static Card CardIn(CardStatus status) => new() { Status = status, DailyLimit = 100m };

    [Fact]
    public void ActiveCard_CanBeFrozenAndCancelled()
    {
        var card = CardIn(CardStatus.Active);

        card.Freeze();
        Assert.Equal(CardStatus.Frozen, card.Status);

        card.Unfreeze();
        Assert.Equal(CardStatus.Active, card.Status);

        card.Cancel();
        Assert.Equal(CardStatus.Cancelled, card.Status);
    }

    [Fact]
    public void FrozenCard_CanBeCancelledDirectly()
    {
        var card = CardIn(CardStatus.Frozen);

        card.Cancel();

        Assert.Equal(CardStatus.Cancelled, card.Status);
    }

    public static TheoryData<CardStatus, string> NotAllowed => new()
    {
        { CardStatus.Active, "unfreeze" },
        { CardStatus.Frozen, "freeze" },
        { CardStatus.Cancelled, "freeze" },
        { CardStatus.Cancelled, "unfreeze" },
        { CardStatus.Cancelled, "cancel" },
    };

    [Theory]
    [MemberData(nameof(NotAllowed))]
    public void NotAllowedTransitions_Throw409AndLeaveTheStatus(CardStatus status, string action)
    {
        var card = CardIn(status);
        Action act = action switch { "freeze" => card.Freeze, "unfreeze" => card.Unfreeze, _ => card.Cancel };

        var error = Assert.Throws<InvalidCardStateException>(act);

        Assert.Equal("INVALID_CARD_STATE", error.Code);
        Assert.Equal(status, card.Status);
    }

    [Theory]
    [InlineData(CardStatus.Active, null)]
    [InlineData(CardStatus.Frozen, "CARD_FROZEN")]
    [InlineData(CardStatus.Cancelled, "CARD_CANCELLED")]
    public void PaymentDeclineReason_DependsOnTheState(CardStatus status, string? reason)
    {
        Assert.Equal(reason, CardIn(status).State.PaymentDeclineReason);
    }

    [Fact]
    public void SettingsChange_IsAllowedUnlessCancelled()
    {
        CardIn(CardStatus.Active).State.EnsureSettingsCanChange("change the PIN of");
        CardIn(CardStatus.Frozen).State.EnsureSettingsCanChange("change the PIN of");

        Assert.Throws<InvalidCardStateException>(() => CardIn(CardStatus.Cancelled).State.EnsureSettingsCanChange("change the PIN of"));
    }

    [Fact]
    public void ReserveAndRelease_CountPerDay()
    {
        var card = CardIn(CardStatus.Active);
        var monday = new DateOnly(2026, 12, 7);

        card.Reserve(30m, monday);
        card.Reserve(20m, monday);
        Assert.Equal(50m, card.SpentOn(monday));

        card.Release(20m, monday);
        card.Release(10m, monday.AddDays(-1)); // a release for another day changes nothing
        Assert.Equal(30m, card.SpentOn(monday));

        card.Release(99m, monday);
        Assert.Equal(0m, card.SpentOn(monday));

        Assert.Equal(0m, card.SpentOn(monday.AddDays(1)));
        card.Reserve(5m, monday.AddDays(1)); // a new day starts from zero
        Assert.Equal(5m, card.SpentOn(monday.AddDays(1)));
        Assert.Equal(0m, card.SpentOn(monday));
    }
}
