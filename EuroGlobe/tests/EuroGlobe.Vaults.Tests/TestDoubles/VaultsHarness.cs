using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// The production registration against a real database, with other modules' services replaced by fakes.
internal sealed class VaultsHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;
    private readonly string _connectionString;

    public VaultsHarness(string connectionString, params (string Key, string? Value)[] settings)
    {
        _connectionString = connectionString;
        Gateway = new FailingVaultAccountGateway(new InMemoryVaultAccountGateway());
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TestSupport.Environment(Environments.Development));
        services.AddSingleton<IVaultAccountGateway>(Gateway);
        services.AddVaultsModule(TestSupport.Configuration([("ConnectionStrings:EuroGlobe", connectionString), .. settings]));
        services.AddSingleton<IAuditLog>(Audit);
        services.AddSingleton<ICurrentUser>(CurrentUser);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IScaService>(Sca);
        services.AddSingleton<IVaultNotifier>(Notifier);
        services.AddSingleton<IUserDirectory>(Directory);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public FailingVaultAccountGateway Gateway { get; }

    public FakeAuditLog Audit { get; } = new();

    public FakeCurrentUser CurrentUser { get; } = new();

    public FakeClock Clock { get; } = new(Now);

    public FakeScaService Sca { get; } = new();

    public FakeVaultNotifier Notifier { get; } = new();

    public FakeUserDirectory Directory { get; } = new();

    public IServiceProvider Services => _provider;

    // A new scope per call, like one HTTP request.
    public async Task<T> RunAsync<TService, T>(Func<TService, Task<T>> action)
        where TService : notnull
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public Task<T> AsAsync<T>(Guid userId, Func<IVaultService, Task<T>> action)
    {
        CurrentUser.UserId = userId;
        return RunAsync<IVaultService, T>(action);
    }

    public async Task<T> QueryAsync<T>(Func<VaultsDbContext, Task<T>> query)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<VaultsDbContext>());
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();

        // Every test has its own database, so its pool would otherwise keep idle connections open until the run ends
        // and the container runs out of connections.
        await using var connection = new NpgsqlConnection(_connectionString);
        NpgsqlConnection.ClearPool(connection);
    }
}
