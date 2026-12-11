using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace EuroGlobe.Investments.Tests.Postgres;

// One PostgreSQL 17 container for all database tests; each test gets its own fresh database.
public sealed class PostgresFixture : IAsyncLifetime
{
    // Every test database keeps its own idle connection pool, so the default limit of 100 clients is too low.
    // The data is thrown away after the run, so the server skips waiting for the disk (fsync and friends): on
    // Docker Desktop those waits sometimes stall a CREATE DATABASE long enough for another test to time out.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .WithCommand(
            "-c", "max_connections=500",
            "-c", "fsync=off",
            "-c", "synchronous_commit=off",
            "-c", "full_page_writes=off")
        .Build();

    // A slow moment of the container (several test projects share one Docker VM) shouldn't fail a test; the
    // defaults are 15 s to connect and 30 s per command.
    private const int ConnectTimeoutSeconds = 60;
    private const int CommandTimeoutSeconds = 120;

    // Migrated once; every test database is a copy of it, which is much faster than migrating each one.
    private const string Template = "investments_template";

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await ExecuteAsync($"CREATE DATABASE \"{Template}\"");

        var template = ConnectionString(Template);
        await using (var provider = TestSupport.BuildModule(template))
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>().Database.MigrateAsync();
        }

        // PostgreSQL copies a template only while nobody is connected to it.
        await using var connection = new NpgsqlConnection(template);
        NpgsqlConnection.ClearPool(connection);
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    // Creates a fresh database with the investments migrations applied.
    public async Task<string> CreateDatabaseAsync()
    {
        // The tests of this collection run one after another, so the idle connections of earlier tests' databases
        // are no longer needed; without this they pile up and the server starts timing out.
        NpgsqlConnection.ClearAllPools();

        var name = "test_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{Template}\"");
        return ConnectionString(name);
    }

    private string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Timeout = ConnectTimeoutSeconds,
            CommandTimeout = CommandTimeoutSeconds,
        }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        await using var admin = new NpgsqlConnection(_container.GetConnectionString());
        await admin.OpenAsync();
        await using var command = new NpgsqlCommand(sql, admin);
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
