using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Dashboard.Tests.TestDoubles;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    public static AccountSummary Account(Guid owner, string currency = "EUR", decimal balance = 100m, decimal available = 100m,
        string type = "Individual", string status = "Active") =>
        new(Guid.NewGuid(), owner, "LT00" + Guid.NewGuid().ToString("N")[..16], currency, type, balance, available, status);

    public static InvestmentSummary Summary(params InvestmentHistoryPoint[] history) => new(
        125m, 100m, 25m, 25m, true, true,
        [new InvestmentAllocation("BTC", "Bitcoin", 125m, 100m)],
        history,
        80m);
}

internal sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow => TestData.Now;
}

// Only the method the dashboard calls; the rest isn't part of this module's contract use.
internal sealed class FakeAccountService : IAccountService
{
    public List<AccountSummary> Accounts { get; } = [];

    public Exception? Fail { get; set; }

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Fail is not null
            ? Task.FromException<IReadOnlyList<AccountSummary>>(Fail)
            : Task.FromResult<IReadOnlyList<AccountSummary>>(Accounts.Where(a => a.OwnerId == userId).ToList());

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class FakeInvestmentSummaryService : IInvestmentSummaryService
{
    public InvestmentSummary Summary { get; set; } = TestData.Summary();

    public Exception? Fail { get; set; }

    public int? LastHistoryDays { get; private set; }

    public Task<InvestmentSummary> GetSummaryAsync(Guid userId, int historyDays, CancellationToken cancellationToken = default)
    {
        LastHistoryDays = historyDays;
        return Fail is not null ? Task.FromException<InvestmentSummary>(Fail) : Task.FromResult(Summary);
    }
}

internal sealed class FakeLeasingSummaryService : ILeasingSummaryService
{
    public List<LeasingSummary> Leases { get; } = [];

    public Exception? Fail { get; set; }

    public Task<IReadOnlyList<LeasingSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Fail is not null ? Task.FromException<IReadOnlyList<LeasingSummary>>(Fail) : Task.FromResult<IReadOnlyList<LeasingSummary>>(Leases);
}

internal sealed class FakeVaultSummaryService : IVaultSummaryService
{
    public List<VaultSummary> Vaults { get; } = [];

    public Exception? Fail { get; set; }

    public Task<IReadOnlyList<VaultSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Fail is not null ? Task.FromException<IReadOnlyList<VaultSummary>>(Fail) : Task.FromResult<IReadOnlyList<VaultSummary>>(Vaults);
}

internal sealed class FakeExchangeRateService : IExchangeRateService
{
    public ExchangeRate Rate { get; set; } = new("EUR", "USD", 1.08m, TestData.Now, false);

    public Exception? Fail { get; set; }

    public (string Base, string Quote)? LastPair { get; private set; }

    public Task<ExchangeRate> GetRateAsync(string baseCurrency, string quoteCurrency, CancellationToken cancellationToken = default)
    {
        LastPair = (baseCurrency, quoteCurrency);
        return Fail is not null ? Task.FromException<ExchangeRate>(Fail) : Task.FromResult(Rate);
    }
}
