using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EuroGlobe.Investments.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class InvestmentsPersistenceTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = TestSupport.Now;

    // Runs the action on a fresh DbContext, so reads come from the database and not from the change tracker.
    private static async Task<T> WithDbAsync<T>(string connectionString, Func<InvestmentsDbContext, Task<T>> action)
    {
        await using var provider = TestSupport.BuildModule(connectionString);
        await using var scope = provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>());
    }

    private static Task WithDbAsync(string connectionString, Func<InvestmentsDbContext, Task> action) =>
        WithDbAsync(connectionString, async db =>
        {
            await action(db);
            return true;
        });

    private static async Task<List<string>> ReadAsync(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : reader.GetValue(i).ToString())));
        }

        return rows;
    }

    private static string UniqueViolation(DbUpdateException ex) =>
        Assert.IsType<PostgresException>(ex.InnerException).SqlState;

    [Fact]
    public async Task Migration_CreatesInvestmentsSchemaTablesAndOwnHistory()
    {
        var tables = await ReadAsync(await postgres.CreateDatabaseAsync(),
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'investments' ORDER BY table_name");

        Assert.Equal(["__EFMigrationsHistory", "holdings", "orders", "portfolio_snapshots", "portfolios", "price_quotes", "round_up_receipts", "round_up_settings"], tables);
    }

    [Theory]
    [InlineData("holdings", "units", "numeric|28|10")]
    [InlineData("holdings", "cost_basis_eur", "numeric|19|2")]
    [InlineData("orders", "amount_eur", "numeric|19|2")]
    [InlineData("orders", "price_eur", "numeric|19|8")]
    [InlineData("orders", "units", "numeric|28|10")]
    [InlineData("orders", "source", "character varying||")]
    [InlineData("orders", "executed_at", "timestamp with time zone||")]
    [InlineData("price_quotes", "price_eur", "numeric|19|8")]
    [InlineData("portfolio_snapshots", "date", "date||")]
    [InlineData("round_up_settings", "allocations", "jsonb||")]
    public async Task Migration_Columns_HaveAgreedTypes(string table, string column, string expected)
    {
        var rows = await ReadAsync(await postgres.CreateDatabaseAsync(),
            "SELECT data_type, numeric_precision, numeric_scale FROM information_schema.columns WHERE table_schema = 'investments' AND table_name = @t AND column_name = @c",
            ("t", table), ("c", column));

        Assert.Equal(expected, Assert.Single(rows));
    }

    [Fact]
    public async Task Portfolio_WithHoldings_RoundTripsWithTenDecimalUnits()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var portfolio = new InvestmentPortfolio(Guid.NewGuid());
        portfolio.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 0.60m, 85123.45m, Now));
        portfolio.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "SPY", 10m, 523.17m, Now));

        await WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(portfolio);
            return db.SaveChangesAsync();
        });

        var loaded = await WithDbAsync(connectionString, db =>
            db.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.UserId == portfolio.UserId));

        Assert.Equal(portfolio.Id, loaded.Id);
        Assert.Equal(["BTC", "SPY"], loaded.Holdings.Select(h => h.AssetSymbol).Order());
        var btc = loaded.FindHolding("BTC")!;
        Assert.Equal(0.0000070486m, btc.Units); // 0.60 / 85123.45, rounded to 10 decimals
        Assert.Equal(0.60m, btc.CostBasisEur);
        Assert.Equal(10.60m, loaded.TotalInvestedEur);
    }

    [Fact]
    public async Task Portfolio_SecondPortfolioForSameUser_IsRejected()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var userId = Guid.NewGuid();
        await WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(new InvestmentPortfolio(userId));
            return db.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(new InvestmentPortfolio(userId));
            return db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, UniqueViolation(ex));
    }

    [Fact]
    public async Task Holding_AddedAfterReload_IsSavedToTheSamePortfolio()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var portfolio = new InvestmentPortfolio(Guid.NewGuid());
        await WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(portfolio);
            return db.SaveChangesAsync();
        });

        await WithDbAsync(connectionString, async db =>
        {
            var loaded = await db.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.Id == portfolio.Id);
            loaded.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
            await db.SaveChangesAsync();
        });

        var holdings = await WithDbAsync(connectionString, db => db.Holdings.AsNoTracking().ToListAsync());
        Assert.Equal(0.0001m, Assert.Single(holdings).Units);
    }

    [Fact]
    public async Task Holding_TwoParallelUpdates_SecondSaveFailsInsteadOfLosingUnits()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var portfolio = new InvestmentPortfolio(Guid.NewGuid());
        portfolio.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
        await WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(portfolio);
            return db.SaveChangesAsync();
        });

        await using var first = TestSupport.BuildModule(connectionString);
        await using var second = TestSupport.BuildModule(connectionString);
        await using var firstScope = first.CreateAsyncScope();
        await using var secondScope = second.CreateAsyncScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();
        var a = await firstDb.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.Id == portfolio.Id);
        var b = await secondDb.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.Id == portfolio.Id);

        a.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
        b.ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
        await firstDb.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondDb.SaveChangesAsync());
    }

    [Fact]
    public async Task Holding_SameAssetTwiceInOnePortfolio_IsRejected()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var portfolio = new InvestmentPortfolio(Guid.NewGuid());
        await WithDbAsync(connectionString, db =>
        {
            db.Portfolios.Add(portfolio);
            return db.SaveChangesAsync();
        });

        // Two round-ups that each create the first BTC holding of the same loaded portfolio.
        await using var first = TestSupport.BuildModule(connectionString);
        await using var second = TestSupport.BuildModule(connectionString);
        await using var firstScope = first.CreateAsyncScope();
        await using var secondScope = second.CreateAsyncScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();
        (await firstDb.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.Id == portfolio.Id))
            .ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
        (await secondDb.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.Id == portfolio.Id))
            .ApplyOrder(InvestmentOrder.CreateManual(portfolio.UserId, "BTC", 5m, 50000m, Now));
        await firstDb.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => secondDb.SaveChangesAsync());

        Assert.Equal(PostgresErrorCodes.UniqueViolation, UniqueViolation(ex));
    }

    [Fact]
    public async Task Order_RoundUp_RoundTripsEveryField()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var transactionId = Guid.NewGuid();
        var order = InvestmentOrder.CreateRoundUp(Guid.NewGuid(), transactionId, "BTC", 0.60m, 85123.45678901m, Now);
        await WithDbAsync(connectionString, db =>
        {
            db.Orders.Add(order);
            return db.SaveChangesAsync();
        });

        var loaded = await WithDbAsync(connectionString, db => db.Orders.AsNoTracking().SingleAsync());

        Assert.Equal(
            (order.Id, order.UserId, "BTC", 0.60m, 85123.45678901m, order.Units, OrderSource.RoundUp, (Guid?)transactionId, Now),
            (loaded.Id, loaded.UserId, loaded.AssetSymbol, loaded.AmountEur, loaded.PriceEur, loaded.Units, loaded.Source, loaded.SourceTransactionId, loaded.ExecutedAt));
        var source = await ReadAsync(connectionString, "SELECT source FROM investments.orders");
        Assert.Equal("RoundUp", Assert.Single(source));
    }

    [Fact]
    public async Task Order_SameRoundUpAndAssetTwice_IsRejected()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var userId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        await WithDbAsync(connectionString, db =>
        {
            db.Orders.Add(InvestmentOrder.CreateRoundUp(userId, transactionId, "BTC", 0.60m, 50000m, Now));
            return db.SaveChangesAsync();
        });

        // A replayed PaymentCompleted after a restart: the portfolio's in-memory check is empty again.
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(connectionString, db =>
        {
            db.Orders.Add(InvestmentOrder.CreateRoundUp(userId, transactionId, "BTC", 0.60m, 50000m, Now));
            return db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, UniqueViolation(ex));
    }

    [Fact]
    public async Task Order_OneRoundUpSplitOverTwoAssetsAndManualOrders_AreAllAccepted()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var userId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();

        await WithDbAsync(connectionString, db =>
        {
            db.Orders.AddRange(
                InvestmentOrder.CreateRoundUp(userId, transactionId, "BTC", 0.48m, 50000m, Now),
                InvestmentOrder.CreateRoundUp(userId, transactionId, "SPY", 0.12m, 500m, Now),
                InvestmentOrder.CreateManual(userId, "BTC", 10m, 50000m, Now),
                InvestmentOrder.CreateManual(userId, "BTC", 10m, 50000m, Now));
            return db.SaveChangesAsync();
        });

        Assert.Equal(4, await WithDbAsync(connectionString, db => db.Orders.CountAsync()));
    }

    [Fact]
    public async Task RoundUpSettings_RoundTripWithAllocations()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var settings = RoundUpSettings.CreateDefault(Guid.NewGuid());
        settings.SetMultiplier(3);
        settings.SetAllocations([new AssetAllocation("BTC", 70m), new AssetAllocation("SPY", 30m)]);
        await WithDbAsync(connectionString, db =>
        {
            db.RoundUpSettings.Add(settings);
            return db.SaveChangesAsync();
        });

        var loaded = await WithDbAsync(connectionString, db => db.RoundUpSettings.SingleAsync(s => s.UserId == settings.UserId));

        Assert.True(loaded.Enabled);
        Assert.Equal(3, loaded.Multiplier);
        Assert.Equal([new AssetAllocation("BTC", 70m), new AssetAllocation("SPY", 30m)], loaded.Allocations);
    }

    [Fact]
    public async Task RoundUpSettings_ChangedAfterReload_ReplacesTheAllocations()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var settings = RoundUpSettings.CreateDefault(Guid.NewGuid());
        settings.SetAllocations([new AssetAllocation("BTC", 50m), new AssetAllocation("SPY", 50m)]);
        await WithDbAsync(connectionString, db =>
        {
            db.RoundUpSettings.Add(settings);
            return db.SaveChangesAsync();
        });

        await WithDbAsync(connectionString, async db =>
        {
            var loaded = await db.RoundUpSettings.SingleAsync(s => s.UserId == settings.UserId);
            loaded.SetAllocations([new AssetAllocation("SPY", 100m)]);
            loaded.Disable();
            await db.SaveChangesAsync();
        });

        var reloaded = await WithDbAsync(connectionString, db => db.RoundUpSettings.SingleAsync(s => s.UserId == settings.UserId));
        Assert.False(reloaded.Enabled);
        Assert.Equal([new AssetAllocation("SPY", 100m)], reloaded.Allocations);
    }

    [Fact]
    public async Task Snapshot_SecondForSameUserAndDay_IsRejected()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var userId = Guid.NewGuid();
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        await WithDbAsync(connectionString, db =>
        {
            db.Snapshots.AddRange(
                new PortfolioSnapshot(userId, today.AddDays(-1), 100m, 90m, 90m),
                new PortfolioSnapshot(userId, today, 110m, 90m, 90m));
            return db.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => WithDbAsync(connectionString, db =>
        {
            db.Snapshots.Add(new PortfolioSnapshot(userId, today, 120m, 90m, 90m));
            return db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, UniqueViolation(ex));
        var loaded = await WithDbAsync(connectionString, db => db.Snapshots.AsNoTracking().OrderBy(s => s.Date).ToListAsync());
        Assert.Equal([(100m, 90m, 10m), (110m, 90m, 20m)], loaded.Select(s => (s.ValueEur, s.InvestedEur, s.ProfitEur)));
    }

    [Fact]
    public async Task NetInvestedMigration_FillsOldSnapshotsFromTheOrdersBeforeEachRun()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var user = Guid.NewGuid();
        // Back to before the column existed, with data from that time.
        await WithDbAsync(connectionString, db => db.GetService<IMigrator>().MigrateAsync("20261206120000_AddOrderSide"));
        await ReadAsync(connectionString, """
            INSERT INTO investments.orders (id, user_id, asset_symbol, side, amount_eur, price_eur, units, source, executed_at) VALUES
              (gen_random_uuid(), @u, 'BTC', 'Buy', 100, 40000, 0.0025, 'Manual', '2026-12-01 10:00Z'),
              (gen_random_uuid(), @u, 'BTC', 'Buy', 20, 40000, 0.0005, 'RoundUp', '2026-12-02 23:00Z'),
              (gen_random_uuid(), @u, 'BTC', 'Sell', 50, 50000, 0.001, 'Manual', '2026-12-03 09:00Z');
            INSERT INTO investments.portfolio_snapshots (id, user_id, date, value_eur, invested_eur) VALUES
              (gen_random_uuid(), @u, '2026-12-02', 100, 100),
              (gen_random_uuid(), @u, '2026-12-03', 100, 72);
            """, ("u", user));

        await WithDbAsync(connectionString, db => db.Database.MigrateAsync());

        // 2 Dec: the 23:00 round-up came after that day's 22:00 run. 3 Dec: 100 + 20 - 50.
        Assert.Equal(["100.00", "70.00"],
            await ReadAsync(connectionString, "SELECT net_invested_eur::text FROM investments.portfolio_snapshots WHERE user_id = @u ORDER BY date", ("u", user)));
    }
}
