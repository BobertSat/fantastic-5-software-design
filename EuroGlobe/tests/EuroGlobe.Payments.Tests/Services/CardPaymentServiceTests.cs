using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Payments.Services;
using EuroGlobe.Payments.Tests.TestDoubles;

namespace EuroGlobe.Payments.Tests.Services;

public class CardPaymentServiceTests
{
    private readonly FakeCardService _cards = new();
    private readonly FakeAccountService _accounts = new();
    private readonly RecordingEventBus _events = new();
    private readonly Guid _cardId = Guid.NewGuid();

    private CardPaymentService Service => new(_cards, _accounts, _events);

    [Fact]
    public async Task Payment_ChargesOnlyThePurchase_AndAnnouncesTheRoundUpForInvestments()
    {
        var result = await Service.ProcessAsync(_cardId, 2.40m, "eur", "Caffeine Roasters");

        Assert.True(result.Success);
        Assert.Equal(2.40m, result.Amount);
        Assert.Equal(0.60m, result.RoundUpAmount);
        Assert.Equal(2.40m, result.TotalCharged);
        Assert.Equal("EUR", result.Currency);

        var debit = Assert.Single(_accounts.Debits);
        Assert.Equal(_cards.AccountId, debit.AccountId);
        Assert.Equal(result.TransactionId, debit.Reference);
        Assert.Equal(new LedgerLine(2.40m, LedgerEntryType.CardPayment, "Card payment: Caffeine Roasters"), Assert.Single(debit.Lines));

        var evt = Assert.IsType<PaymentCompleted>(Assert.Single(_events.Published));
        Assert.Equal(new PaymentCompleted(result.TransactionId!.Value, _cards.UserId, 2.40m, 0.60m, "EUR", _cards.AccountId), evt);
    }

    [Fact]
    public async Task WholeEuroPayment_HasNoRoundUpLine()
    {
        var result = await Service.ProcessAsync(_cardId, 5m, "EUR", "Shop");

        Assert.Equal(0m, result.RoundUpAmount);
        var line = Assert.Single(Assert.Single(_accounts.Debits).Lines);
        Assert.Equal(LedgerEntryType.CardPayment, line.Type);
        Assert.Equal(5m, line.Amount);
    }

    [Fact]
    public async Task CardIsValidatedForThePurchaseOnly()
    {
        await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop");

        Assert.Equal(2.40m, _cards.LastAmount);
    }

    [Fact]
    public async Task RejectedCard_FailsWithoutDebitOrEvent()
    {
        _cards.RejectReason = "Card is frozen.";

        var result = await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop");

        Assert.False(result.Success);
        Assert.Equal("Card is frozen.", result.FailureReason);
        Assert.Empty(_accounts.Debits);
        Assert.Empty(_events.Published);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.234)]
    public async Task InvalidAmount_FailsWithoutDebit(decimal amount)
    {
        var result = await Service.ProcessAsync(_cardId, amount, "EUR", "Shop");

        Assert.False(result.Success);
        Assert.Null(result.TransactionId);
        Assert.Empty(_accounts.Debits);
    }

    [Fact]
    public async Task FailedDebit_FailsWithTheReason_AndPublishesNothing()
    {
        _accounts.DebitFailure = new InvalidOperationException("Insufficient funds.");

        var result = await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop");

        Assert.False(result.Success);
        Assert.Equal("Insufficient funds.", result.FailureReason);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task FailedDebit_ReleasesTheCardLimit_AndPassesTheAccountCodeOn()
    {
        _accounts.DebitFailure = new AccountOperationException(AccountOperationException.InsufficientFunds, "Not enough money.");

        var result = await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop");

        Assert.False(result.Success);
        Assert.Equal(AccountOperationException.InsufficientFunds, result.FailureCode);
        Assert.Equal([2.40m], _cards.Released);
    }

    [Fact]
    public async Task SomeoneElsesCard_IsRefused_AndTheLimitReleased()
    {
        var result = await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop", payerId: Guid.NewGuid());

        Assert.False(result.Success);
        Assert.Equal(CardPaymentResult.CardNotYours, result.FailureCode);
        Assert.Equal([2.40m], _cards.Released);
        Assert.Empty(_accounts.Debits);
    }

    [Fact]
    public async Task TheCardsOwner_CanPay()
        => Assert.True((await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop", payerId: _cards.UserId)).Success);

    [Fact]
    public async Task NonEurPayment_HasNoRoundUp()
    {
        var result = await Service.ProcessAsync(_cardId, 2.40m, "USD", "Shop");

        Assert.True(result.Success);
        Assert.Equal(0m, result.RoundUpAmount);
        Assert.Equal(0m, Assert.IsType<PaymentCompleted>(Assert.Single(_events.Published)).RoundedAmount);
    }

    [Fact]
    public async Task InvalidAmount_IsValidationFailed()
        => Assert.Equal(AccountOperationException.ValidationFailed, (await Service.ProcessAsync(_cardId, 0m, "EUR", "Shop")).FailureCode);

    [Fact]
    public async Task EventBusFailure_DoesNotFailThePayment()
    {
        _events.Fail = true;

        var result = await Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop");

        Assert.True(result.Success);
        Assert.Single(_accounts.Debits);
    }

    [Fact]
    public async Task Cancellation_IsNotTurnedIntoAFailedResult()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service.ProcessAsync(_cardId, 2.40m, "EUR", "Shop", cancellationToken: cts.Token));
    }

    [Fact]
    public async Task EachPayment_GetsItsOwnId()
    {
        var first = await Service.ProcessAsync(_cardId, 1.50m, "EUR", "Shop");
        var second = await Service.ProcessAsync(_cardId, 1.50m, "EUR", "Shop");

        Assert.NotEqual(first.TransactionId, second.TransactionId);
    }
}
