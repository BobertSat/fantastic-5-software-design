using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EuroGlobe.Leasing.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class LeasingPersistenceTests(PostgresFixture postgres)
{
    private static async Task<List<string>> QueryStringsAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    [Fact]
    public async Task Migration_FreshDatabase_CreatesLeasingSchemaTablesAndOwnHistoryTable()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        var tables = await QueryStringsAsync(connectionString,
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'leasing' ORDER BY table_name");

        Assert.Equal(new[] { "__EFMigrationsHistory", "leasing_contracts", "vehicles" }, tables);
    }

    [Fact]
    public async Task Migration_UsesTeamColumnTypes()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        var columns = await QueryStringsAsync(connectionString, """
            SELECT column_name || ':' || data_type || coalesce('(' || numeric_precision || ',' || numeric_scale || ')', '')
            FROM information_schema.columns
            WHERE table_schema = 'leasing' AND table_name = 'leasing_contracts'
            """);

        Assert.Contains("monthly_fee:numeric(19,2)", columns);
        Assert.Contains("vehicle_price:numeric(19,2)", columns);
        Assert.Contains("down_payment:numeric(19,2)", columns);
        Assert.Contains("residual_value:numeric(19,2)", columns);
        Assert.Contains("insurance_monthly_price:numeric(19,2)", columns);
        Assert.Contains("id:uuid", columns);
        Assert.Contains("state:character varying", columns);
        Assert.Contains("next_billing_date:date", columns);
        Assert.Contains("last_payment_on:date", columns);
        Assert.Contains("created_at:timestamp with time zone", columns);
    }

    [Fact]
    public async Task Migration_IndexesActiveContractsByNextBillingDate()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        var indexes = await QueryStringsAsync(connectionString,
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'leasing' AND tablename = 'leasing_contracts'");

        Assert.Contains(indexes, i => i.Contains("(state, next_billing_date)"));
    }

    [Fact]
    public async Task Seed_HasTheFourDemoCars()
    {
        await using var harness = new LeasingHarness(await postgres.CreateDatabaseAsync());

        var vehicles = await harness.QueryAsync(db => db.Vehicles.OrderBy(v => v.Price).ToListAsync());

        Assert.Equal(
            new[]
            {
                ("Volkswagen ID.4", 45_500m, 0, "VW Vilnius"),
                ("Tesla Model 3 Long Range", 49_990m, 5, "Tesla Vilnius"),
                ("Audi Q4 45 e-tron", 56_200m, 3, "Audi Vilnius"),
                ("Porsche Taycan 4S", 120_000m, 2, "Porsche Vilnius"),
            },
            vehicles.Select(v => (v.Model, v.Price, v.Stock, v.DealerName)));
        Assert.All(vehicles, v => Assert.Equal(17, v.Vin.Length));
        Assert.Equal(VehicleSeed.AudiQ4Id, vehicles.Single(v => v.Model.StartsWith("Audi")).Id);
    }

    [Fact]
    public async Task Contract_RoundTrip_KeepsEveryField()
    {
        await using var harness = new LeasingHarness(await postgres.CreateDatabaseAsync());
        var contract = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), VehicleSeed.AudiQ4Id, 36, 20_000, 56_200m, 5_620m, 39_340m,
            BaseInsuranceType.Franchise, true, true, 63m, 431.42m, TestContracts.CreatedAt);
        contract.Activate(new DateOnly(2026, 12, 31));
        contract.RecordPayment(new DateOnly(2026, 12, 31));
        await harness.QueryAsync(async db =>
        {
            db.Contracts.Add(contract);
            return await db.SaveChangesAsync();
        });

        var loaded = await harness.QueryAsync(db => db.Contracts.SingleAsync(c => c.Id == contract.Id));

        Assert.Equal(
            (contract.UserId, contract.AccountId, contract.VehicleId, contract.TermMonths, contract.AnnualKm),
            (loaded.UserId, loaded.AccountId, loaded.VehicleId, loaded.TermMonths, loaded.AnnualKm));
        Assert.Equal(
            (56_200m, 5_620m, 39_340m, 63m, 431.42m),
            (loaded.VehiclePrice, loaded.DownPayment, loaded.ResidualValue, loaded.InsuranceMonthlyPrice, loaded.MonthlyFee));
        Assert.Equal((BaseInsuranceType.Franchise, true, true), (loaded.BaseInsurance, loaded.HasExtendedWarranty, loaded.HasTravelCoverage));
        Assert.Equal(LeasingState.Active, loaded.State);
        Assert.Equal(1, loaded.PaymentsMade);
        Assert.Equal(new DateOnly(2026, 12, 31), loaded.BillingAnchor);
        Assert.Equal(new DateOnly(2027, 1, 31), loaded.NextBillingDate);
        Assert.Equal(new DateOnly(2026, 12, 31), loaded.LastPaymentOn);
        Assert.Equal(TestContracts.CreatedAt, loaded.CreatedAt);
    }

    [Fact]
    public async Task Contract_StateIsStoredByName()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var harness = new LeasingHarness(connectionString);
        var contract = TestContracts.New(vehicleId: VehicleSeed.TeslaModel3Id);
        contract.Reject("Insurer declined: test");
        await harness.QueryAsync(async db =>
        {
            db.Contracts.Add(contract);
            return await db.SaveChangesAsync();
        });

        var stored = await QueryStringsAsync(connectionString, "SELECT state || '/' || base_insurance FROM leasing.leasing_contracts");

        Assert.Equal(new[] { "Rejected/FullKasko" }, stored);
    }

    [Fact]
    public async Task Contract_ForUnknownVehicle_IsRefusedByTheDatabase()
    {
        await using var harness = new LeasingHarness(await postgres.CreateDatabaseAsync());

        await Assert.ThrowsAsync<DbUpdateException>(() => harness.QueryAsync(async db =>
        {
            db.Contracts.Add(TestContracts.New());
            return await db.SaveChangesAsync();
        }));
    }
}
