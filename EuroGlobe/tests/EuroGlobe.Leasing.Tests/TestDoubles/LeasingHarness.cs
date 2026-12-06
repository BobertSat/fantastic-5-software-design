using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

// The production registration against a real database, with the other modules replaced by fakes.
internal sealed class LeasingHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    public LeasingHarness(string connectionString, params (string Key, string? Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(Logs));
        services.AddLeasingModule(LeasingTestContext.Configuration([("ConnectionStrings:EuroGlobe", connectionString), .. settings]));
        services.AddSingleton<IAccountService>(Accounts);
        services.AddSingleton<IScaService>(Sca);
        services.AddSingleton<IAuditLog>(Audit);
        services.AddSingleton<ICurrentUser>(CurrentUser);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IKycStatusService>(Kyc);
        Kyc.Verify(CurrentUser.UserId!.Value);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public FakeAccountService Accounts { get; } = new();

    public FakeScaService Sca { get; } = new();

    public FakeKycStatusService Kyc { get; } = new();

    public ListLoggerProvider Logs { get; } = new();

    public FakeAuditLog Audit { get; } = new();

    public FakeCurrentUser CurrentUser { get; } = new() { UserId = Guid.NewGuid() };

    public FakeClock Clock { get; } = new(Now);

    public IServiceProvider Services => _provider;

    // A new scope per call, like one HTTP request.
    public async Task<T> RunAsync<T>(Func<ILeasingService, Task<T>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ILeasingService>());
    }

    public async Task<T> QueryAsync<T>(Func<LeasingDbContext, Task<T>> query)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<LeasingDbContext>());
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}
