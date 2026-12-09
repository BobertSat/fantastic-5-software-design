using EuroGlobe.Accounts;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Audit;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Tests.Fakes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>
/// One PostgreSQL 17 container for all database tests; each test gets its own fresh database with the identity and
/// audit migrations, plus member 2's accounts tables (card tests open real accounts).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public async Task<string> CreateDatabaseAsync()
    {
        // Each earlier test's database keeps idle pooled connections open; close them, or the container's
        // max_connections (100) runs out and Log_ManyWritersAtOnce (25 connections at once) fails with
        // "53300: too many clients already". Same fix as the Mortgages tests.
        NpgsqlConnection.ClearAllPools();

        var name = "test_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name }.ConnectionString;
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<AuditDbContext>().Database.MigrateAsync();
        await MigrateAccountsAsync(connectionString);

        return connectionString;
    }

    /// <summary>
    /// Applies every DbContext the Accounts module registers. Its contexts are internal to that module, so they are
    /// found through the registration instead of by name.
    /// </summary>
    private static async Task MigrateAccountsAsync(string connectionString)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IClock>(new FakeClock(DateTimeOffset.UtcNow))
            .AddAccountsModule(TestSupport.Configuration(("ConnectionStrings:EuroGlobe", connectionString)));
        var contextTypes = services.Select(d => d.ServiceType).Where(t => t.IsSubclassOf(typeof(DbContext))).Distinct().ToList();

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        foreach (var type in contextTypes)
        {
            await ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Database.MigrateAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
