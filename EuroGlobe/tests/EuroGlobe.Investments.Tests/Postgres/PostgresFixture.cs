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
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .WithCommand("-c", "max_connections=500")
        .Build();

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
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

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
