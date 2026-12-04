using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Persistence;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EuroGlobe.Vaults.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class VaultPersistenceTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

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

    private static Vault ActiveVault(out Guid laura, out Guid tomas, out Guid late)
    {
        laura = Guid.NewGuid();
        tomas = Guid.NewGuid();
        late = Guid.NewGuid();
        var vault = Vault.Create("Flat Vilnius Rent", "EUR", Guid.NewGuid(), 2, [laura, tomas, late], 10, Now);
        vault.Accept(laura, Now.AddMinutes(1));
        vault.Accept(tomas, Now.AddMinutes(2));
        vault.Finalize(vault.CreatedBy, Guid.NewGuid(), Iban.Generate(), Now.AddMinutes(3));
        return vault;
    }

    [Fact]
    public async Task Migration_CreatesVaultsSchemaTablesAndOwnHistory()
    {
        var tables = await ReadAsync(await postgres.CreateDatabaseAsync(),
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'vaults' ORDER BY table_name");

        Assert.Equal(["__EFMigrationsHistory", "vault_members", "vaults", "withdrawal_approvals", "withdrawal_requests"], tables);
        Assert.Equal(["__EFMigrationsHistory", "vault_members", "vaults"], tables);
    }

    [Theory]
    [InlineData("vaults", "currency", "character|3")]
    [InlineData("vaults", "status", "character varying|20")]
    [InlineData("vaults", "iban", "character varying|34")]
    [InlineData("vaults", "created_at", "timestamp with time zone|")]
    [InlineData("vault_members", "role", "character varying|20")]
    [InlineData("vault_members", "status", "character varying|20")]
    public async Task Migration_Columns_HaveAgreedTypes(string table, string column, string expected)
    {
        var rows = await ReadAsync(await postgres.CreateDatabaseAsync(),
            "SELECT data_type, character_maximum_length FROM information_schema.columns WHERE table_schema = 'vaults' AND table_name = @t AND column_name = @c",
            ("t", table), ("c", column));

        Assert.Equal(expected, Assert.Single(rows));
    }

    [Fact]
    public async Task RoundTrip_ActiveVaultWithMembers_KeepsEveryField()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var vault = ActiveVault(out var laura, out _, out var late);
        await using (var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString)))
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VaultsDbContext>();
            db.Vaults.Add(vault);
            await db.SaveChangesAsync();
        }

        await using var reader = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await using var readScope = reader.CreateAsyncScope();
        var loaded = await readScope.ServiceProvider.GetRequiredService<VaultsDbContext>().Vaults
            .AsNoTracking().Include(v => v.Members).SingleAsync(v => v.Id == vault.Id);

        Assert.Equal((vault.Name, vault.Currency, vault.CreatedBy, vault.Threshold, vault.Status, vault.AccountId, vault.Iban, vault.CreatedAt),
            (loaded.Name, loaded.Currency, loaded.CreatedBy, loaded.Threshold, loaded.Status, loaded.AccountId, loaded.Iban, loaded.CreatedAt));
        Assert.Equal(4, loaded.Members.Count);
        var member = loaded.MemberOf(laura)!;
        Assert.Equal((VaultRole.Member, MemberStatus.Active, Now, (DateTimeOffset?)Now.AddMinutes(1)),
            (member.Role, member.Status, member.InvitedAt, member.RespondedAt));
        Assert.Equal(MemberStatus.Declined, loaded.MemberOf(late)!.Status);
        Assert.Equal(VaultRole.Admin, loaded.MemberOf(vault.CreatedBy)!.Role);
    }

    [Fact]
    public async Task Members_SameVaultAndUserTwice_IsRefusedByTheDatabase()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var vault = ActiveVault(out var laura, out _, out _);
        await using (var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString)))
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VaultsDbContext>();
            db.Vaults.Add(vault);
            await db.SaveChangesAsync();
        }

        var ex = await Assert.ThrowsAsync<PostgresException>(() => ReadAsync(connectionString,
            "INSERT INTO vaults.vault_members (vault_id, user_id, role, status, invited_at) VALUES (@v, @u, 'Member', 'Invited', now())",
            ("v", vault.Id), ("u", laura)));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
    }

    [Fact]
    public async Task LockVault_UnknownId_IsNull()
    {
        await using var harness = new VaultsHarness(await postgres.CreateDatabaseAsync());

        var vault = await harness.QueryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            return await db.LockVaultAsync(Guid.NewGuid(), CancellationToken.None);
        });

        Assert.Null(vault);
    }
}
