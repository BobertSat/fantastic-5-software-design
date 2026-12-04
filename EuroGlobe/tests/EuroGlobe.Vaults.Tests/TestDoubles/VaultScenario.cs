using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// An active 3-member vault (Jonas is the admin) with money in it, for the withdrawal tests.
internal sealed class VaultScenario(VaultsHarness harness)
{
    public const string ToIban = "LT121000011101001000";

    public Guid Jonas { get; } = Guid.NewGuid();

    public Guid Laura { get; } = Guid.NewGuid();

    public Guid Tomas { get; } = Guid.NewGuid();

    public Guid VaultId { get; private set; }

    public Guid AccountId { get; private set; }

    public async Task<VaultScenario> ActiveAsync(decimal balance = 1_850m, int threshold = 2, params Guid[] extraMembers)
    {
        var vault = await harness.AsAsync(Jonas, s => s.CreateAsync(new CreateVaultRequest("Flat Vilnius Rent", "EUR", [Laura, Tomas, .. extraMembers], threshold)));
        foreach (var member in new[] { Laura, Tomas }.Concat(extraMembers))
        {
            await harness.AsAsync(member, s => s.AcceptAsync(vault.Id));
        }

        await harness.AsAsync(Jonas, s => s.FinalizeAsync(vault.Id));
        VaultId = vault.Id;
        AccountId = (await harness.QueryAsync(db => db.Vaults.SingleAsync(v => v.Id == vault.Id))).AccountId!.Value;
        await harness.Gateway.Inner.DepositAsync(AccountId, balance);
        return this;
    }

    public Task<WithdrawalCreatedView> RequestAsync(Guid by, decimal amount = 900m, string totp = FakeScaService.ValidCode, string toIban = ToIban)
    {
        harness.CurrentUser.UserId = by;
        return harness.RunAsync<IWithdrawalService, WithdrawalCreatedView>(s =>
            s.CreateAsync(VaultId, new CreateWithdrawalRequest(amount, toIban, "Nov 2026 rent", totp)));
    }

    public Task<WithdrawalDecisionView> VoteAsync(Guid by, Guid withdrawalId, WithdrawalDecision decision, string totp = FakeScaService.ValidCode)
    {
        harness.CurrentUser.UserId = by;
        return harness.RunAsync<IWithdrawalService, WithdrawalDecisionView>(s => s.DecideAsync(VaultId, withdrawalId, decision, totp));
    }

    public Task<decimal> AvailableAsync() => harness.Gateway.Inner.GetAvailableBalanceAsync(AccountId);

    public Task<decimal> BalanceAsync() => harness.Gateway.Inner.GetBalanceAsync(AccountId);

    public Task<WithdrawalRequest> LoadAsync(Guid withdrawalId) =>
        harness.QueryAsync(db => db.Withdrawals.AsNoTracking().Include(w => w.Approvals).SingleAsync(w => w.Id == withdrawalId));
}
