using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EuroGlobe.Vaults.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class WithdrawalPersistenceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private VaultsHarness _harness = null!;
    private VaultScenario _vault = null!;

    public async Task InitializeAsync()
    {
        _harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        _vault = await new VaultScenario(_harness).ActiveAsync();
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task RoundTrip_RequestWithVotes_KeepsEveryField()
    {
        var request = WithdrawalRequest.Create(_vault.VaultId, _vault.Jonas, 900.55m, VaultScenario.ToIban, "Rent", VaultsHarness.Now, TimeSpan.FromHours(24));
        request.Approve(_vault.Laura, VaultsHarness.Now.AddMinutes(1));
        request.Fail("Stopped by the chain", VaultsHarness.Now.AddMinutes(2));
        await _harness.QueryAsync(db =>
        {
            db.Withdrawals.Add(request);
            return db.SaveChangesAsync();
        });

        var loaded = await _vault.LoadAsync(request.Id);

        Assert.Equal((request.VaultId, request.RequestedBy, 900.55m, request.ToIban, "Rent", WithdrawalStatus.Rejected),
            (loaded.VaultId, loaded.RequestedBy, loaded.Amount, loaded.ToIban, loaded.Reason, loaded.Status));
        Assert.Equal((request.CreatedAt, request.ExpiresAt, request.DecidedAt, "Stopped by the chain"),
            (loaded.CreatedAt, loaded.ExpiresAt, loaded.DecidedAt, loaded.FailureReason));
        Assert.Equal(2, loaded.ApprovalCount);
        Assert.Equal(VaultsHarness.Now.AddMinutes(1), loaded.VoteOf(_vault.Laura)!.At);
    }

    [Fact]
    public async Task Approvals_SameRequestAndUserTwice_IsRefusedByTheDatabase()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => _harness.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO vaults.withdrawal_approvals (request_id, user_id, decision, at) VALUES ({created.Id}, {_vault.Jonas}, 'Approve', now())")));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
    }

    [Fact]
    public async Task Request_ForAnUnknownVault_IsRefusedByTheDatabase()
    {
        var orphan = WithdrawalRequest.Create(Guid.NewGuid(), _vault.Jonas, 1m, VaultScenario.ToIban, "x", VaultsHarness.Now, TimeSpan.FromHours(1));

        await Assert.ThrowsAsync<DbUpdateException>(() => _harness.QueryAsync(db =>
        {
            db.Withdrawals.Add(orphan);
            return db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task Indexes_StatusExpiresAt_And_VaultId_Exist()
    {
        var indexes = await _harness.QueryAsync(db => db.Database
            .SqlQuery<string>($"SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'vaults' AND tablename = 'withdrawal_requests'")
            .ToListAsync());

        Assert.Contains("ix_withdrawal_requests_status_expires_at", indexes);
        Assert.Contains("ix_withdrawal_requests_vault_id", indexes);
    }

    [Fact]
    public async Task LockWithdrawal_UnknownId_IsNull()
    {
        var request = await _harness.QueryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            return await db.LockWithdrawalAsync(Guid.NewGuid(), CancellationToken.None);
        });

        Assert.Null(request);
    }
}
