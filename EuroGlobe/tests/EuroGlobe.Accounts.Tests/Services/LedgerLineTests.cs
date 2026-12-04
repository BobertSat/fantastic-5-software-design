using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Tests.Services;

public class LedgerLineTests
{
    private readonly ServiceEnv _env = new();
    private AccountService Service => _env.Service;

    [Fact]
    public async Task MultiLineDebit_DebitsTheSum_AndWritesOneTypedEntryPerLineWithTheReference()
    {
        var acc = await _env.NewAccountAsync(10m);
        var paymentId = Guid.NewGuid();

        await Service.DebitAsync(acc.Id,
        [
            new LedgerLine(2.40m, LedgerEntryType.CardPayment, "Card payment: Caffeine"),
            new LedgerLine(0.60m, LedgerEntryType.RoundUp, "Round-up: Caffeine")
        ], paymentId);

        Assert.Equal(7m, await Service.GetBalanceAsync(acc.Id));

        var entries = await _env.Ledger.ListByAccountAsync(acc.Id);
        Assert.Equal(2, entries.Count);
        Assert.Collection(entries,
            e =>
            {
                Assert.Equal(TransactionType.CardPayment, e.Type);
                Assert.Equal(-2.40m, e.Amount);
                Assert.Equal(paymentId, e.Reference);
            },
            e =>
            {
                Assert.Equal(TransactionType.RoundUp, e.Type);
                Assert.Equal(-0.60m, e.Amount);
                Assert.Equal(paymentId, e.Reference);
            });

        Assert.Equal(2, _env.Audit.Entries.Count(a => a.Action == "ACCOUNT_DEBIT"));
        Assert.Contains(_env.Audit.Entries, a => a.Details == $"0.60 EUR: Round-up: Caffeine (ref {paymentId})");
    }

    [Fact]
    public async Task MultiLineDebit_IsAllOrNothing_WhenTheSumIsNotCovered()
    {
        var acc = await _env.NewAccountAsync(2.50m);

        await Assert.ThrowsAsync<InsufficientFundsException>(() => Service.DebitAsync(acc.Id,
        [
            new LedgerLine(2.40m, LedgerEntryType.CardPayment, "coffee"),
            new LedgerLine(0.60m, LedgerEntryType.RoundUp, "round-up")
        ]));

        Assert.Equal(2.50m, await Service.GetBalanceAsync(acc.Id));
        Assert.Empty(await _env.Ledger.ListByAccountAsync(acc.Id));
        Assert.Empty(_env.Audit.Entries);
    }

    [Fact]
    public async Task InvalidLines_AreRejected_WithoutWritingAnything()
    {
        var acc = await _env.NewAccountAsync(100m);

        await Assert.ThrowsAsync<AccountValidationException>(() => Service.DebitAsync(acc.Id, Array.Empty<LedgerLine>()));
        await Assert.ThrowsAsync<AccountValidationException>(
            () => Service.DebitAsync(acc.Id, [new LedgerLine(0m, LedgerEntryType.Withdrawal, "x")]));
        await Assert.ThrowsAsync<AccountValidationException>(
            () => Service.DebitAsync(acc.Id, [new LedgerLine(1.234m, LedgerEntryType.Withdrawal, "x")]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Service.DebitAsync(acc.Id, [new LedgerLine(1m, (LedgerEntryType)99, "x")]));

        Assert.Equal(100m, await Service.GetBalanceAsync(acc.Id));
        Assert.Empty(await _env.Ledger.ListByAccountAsync(acc.Id));
        Assert.Empty(_env.Audit.Entries);
    }

    [Theory]
    [InlineData(LedgerEntryType.Deposit, TransactionType.Deposit)]
    [InlineData(LedgerEntryType.Withdrawal, TransactionType.Withdrawal)]
    [InlineData(LedgerEntryType.CardPayment, TransactionType.CardPayment)]
    [InlineData(LedgerEntryType.Transfer, TransactionType.Transfer)]
    [InlineData(LedgerEntryType.RoundUp, TransactionType.RoundUp)]
    public async Task EveryLedgerEntryType_MapsToTheSameTransactionType(LedgerEntryType type, TransactionType expected)
    {
        var acc = await _env.NewAccountAsync(10m);

        await Service.DebitAsync(acc.Id, [new LedgerLine(1m, type, "x")]);

        Assert.Equal(expected, Assert.Single(await _env.Ledger.ListByAccountAsync(acc.Id)).Type);
    }
}
