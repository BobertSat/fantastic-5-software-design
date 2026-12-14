using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using EuroGlobe.Investments.RoundUps;
using EuroGlobe.Investments.Tests.TestDoubles;
using EuroGlobe.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.RoundUps;

// The real Investments module on PostgreSQL with fake Accounts, prices and audit log.
internal sealed class RoundUpHarness : IAsyncDisposable
{
    private RoundUpHarness(ServiceProvider provider) => Provider = provider;

    public ServiceProvider Provider { get; }

    public FakeAccountService Accounts { get; } = new();

    public FakeMarketPriceService Prices { get; } = new();

    public FakeAuditLog Audit { get; } = new();

    public FakeKycStatusService Kyc { get; } = new();

    public FakeScaService Sca { get; } = new();

    public static RoundUpHarness Create(string connectionString)
    {
        RoundUpHarness? harness = null;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IClock>(new FakeClock(TestSupport.Now));
        services.AddSingleton<IEventBus, InMemoryEventBus>();
        // Registered before the module, so its TryAdd keeps these.
        services.AddSingleton<IAccountService>(_ => harness!.Accounts);
        services.AddSingleton<IAuditLog>(_ => harness!.Audit);
        services.AddSingleton<IKycStatusService>(_ => harness!.Kyc);
        services.AddSingleton<IScaService>(_ => harness!.Sca);
        services.AddScoped<IMarketPriceService>(_ => harness!.Prices);
        services.AddInvestmentsModule(TestSupport.Configuration(("ConnectionStrings:EuroGlobe", connectionString)));
        harness = new RoundUpHarness(services.BuildServiceProvider(validateScopes: true));
        return harness;
    }

    public static PaymentCompleted Payment(Guid userId, decimal amount = 2.40m, decimal roundedAmount = 0.60m, string currency = "EUR", Guid? accountId = null) =>
        new(Guid.NewGuid(), userId, amount, roundedAmount, currency, accountId);

    public async Task InvestAsync(PaymentCompleted payment)
    {
        await using var scope = Provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RoundUpInvestor>().InvestAsync(payment);
    }

    // The user turns round-ups on (SCR-24); default: 1x, all into Bitcoin.
    public Task EnableAsync(Guid userId, int multiplier = 1, params AssetAllocation[] allocations) => WithDbAsync(db =>
    {
        var settings = RoundUpSettings.CreateDefault(userId);
        settings.SetMultiplier(multiplier);
        if (allocations.Length > 0)
        {
            settings.SetAllocations(allocations);
        }

        db.RoundUpSettings.Add(settings);
        return db.SaveChangesAsync();
    });

    public Task DisableAsync(Guid userId) => WithDbAsync(async db =>
    {
        var settings = RoundUpSettings.CreateDefault(userId);
        settings.Disable();
        db.RoundUpSettings.Add(settings);
        await db.SaveChangesAsync();
    });

    public Task<RoundUpReceipt?> ReceiptAsync(Guid transactionId) =>
        WithDbAsync(db => db.RoundUpReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.TransactionId == transactionId));

    public Task<List<RoundUpReceipt>> ReceiptsAsync() => WithDbAsync(db => db.RoundUpReceipts.AsNoTracking().ToListAsync());

    public Task<List<InvestmentOrder>> OrdersAsync() =>
        WithDbAsync(db => db.Orders.AsNoTracking().OrderBy(o => o.AssetSymbol).ToListAsync());

    public Task<InvestmentPortfolio?> PortfolioAsync(Guid userId) =>
        WithDbAsync(db => db.Portfolios.AsNoTracking().Include(p => p.Holdings).SingleOrDefaultAsync(p => p.UserId == userId));

    public async Task<T> WithDbAsync<T>(Func<InvestmentsDbContext, Task<T>> action)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>());
    }

    public Task WithDbAsync(Func<InvestmentsDbContext, Task> action) => WithDbAsync(async db =>
    {
        await action(db);
        return true;
    });

    public ValueTask DisposeAsync() => Provider.DisposeAsync();
}
