using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Accounts;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Vaults.Tests.Api;

// The vault against the real accounts module: members deposit with an ordinary transfer to the vault IBAN.
[Collection(PostgresCollection.Name)]
public sealed class RealAccountsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Totp = FakeScaService.ValidCode;
    private readonly Guid _jonas = Guid.NewGuid();
    private readonly Guid _laura = Guid.NewGuid();
    private readonly Guid _tomas = Guid.NewGuid();
    private ApiFactory _api = null!;

    public async Task InitializeAsync()
    {
        _api = new ApiFactory(await postgres.CreateDatabaseAsync(), realAccounts: true);
        await _api.Services.MigrateAccountsDatabaseAsync();
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private HttpClient As(Guid user) => _api.ClientFor(user);

    private async Task<T> WithAccountsAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    // A member's own EUR account with money in it.
    private Task<AccountSummary> PersonalAccountAsync(Guid user, decimal balance) => WithAccountsAsync(async services =>
    {
        var account = await services.GetRequiredService<AccountManagementService>().CreateAsync(user, "EUR");
        if (balance > 0)
        {
            await services.GetRequiredService<IAccountService>().CreditAsync(account.Id, balance, "Salary");
        }

        return account.ToSummary();
    });

    private Task<decimal> BalanceAsync(Guid accountId) =>
        WithAccountsAsync(services => services.GetRequiredService<IAccountService>().GetBalanceAsync(accountId));

    private async Task<(Guid VaultId, string Iban)> ActiveVaultAsync()
    {
        var created = await (await As(_jonas).PostAsJsonAsync("/api/vaults", new { name = "Flat Vilnius Rent", currency = "EUR", members = new[] { _laura, _tomas } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        await As(_laura).PostAsync($"/api/vaults/{id}/invitations/accept", null);
        await As(_tomas).PostAsync($"/api/vaults/{id}/invitations/accept", null);
        var finalized = await (await As(_jonas).PostAsync($"/api/vaults/{id}/finalize", null)).Content.ReadFromJsonAsync<JsonElement>();
        return (id, finalized.GetProperty("iban").GetString()!);
    }

    [Fact]
    public async Task Finalize_OpensAGroupAccount_OwnedByTheCreator()
    {
        var (_, iban) = await ActiveVaultAsync();

        var accounts = await WithAccountsAsync(services => services.GetRequiredService<IAccountService>().GetAccountsAsync(_jonas));

        var group = Assert.Single(accounts);
        Assert.Equal((iban, "Group", "EUR", "Active"), (group.Iban, group.Type, group.Currency, group.Status));
    }

    [Fact]
    public async Task FullFlow_DepositByTransferToTheVaultIban_Withdraw_Approve_Executed()
    {
        var (vaultId, iban) = await ActiveVaultAsync();
        var laurasAccount = await PersonalAccountAsync(_laura, 2_000m);
        var landlord = await PersonalAccountAsync(Guid.NewGuid(), 0m);

        await WithAccountsAsync(services => services.GetRequiredService<IAccountService>()
            .TransferAsync(laurasAccount.Id, iban, 1_850m, "EUR", Totp));
        var funded = await As(_tomas).GetFromJsonAsync<JsonElement>($"/api/vaults/{vaultId}");

        var request = await (await As(_jonas).PostAsJsonAsync($"/api/vaults/{vaultId}/withdrawals",
            new { amount = 900m, toIban = landlord.Iban, reason = "Nov 2026 rent", totpCode = Totp })).Content.ReadFromJsonAsync<JsonElement>();
        var requestId = request.GetProperty("id").GetGuid();
        var reserved = await As(_tomas).GetFromJsonAsync<JsonElement>($"/api/vaults/{vaultId}");
        var vote = await As(_laura).PostAsJsonAsync($"/api/vaults/{vaultId}/withdrawals/{requestId}/approve", new { decision = "Approve", totpCode = Totp });
        var after = await As(_tomas).GetFromJsonAsync<JsonElement>($"/api/vaults/{vaultId}");

        Assert.Equal(1_850m, funded.GetProperty("balance").GetDecimal());
        Assert.Equal((1_850m, 950m), (reserved.GetProperty("balance").GetDecimal(), reserved.GetProperty("availableBalance").GetDecimal()));
        Assert.Equal("Executed", (await vote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal((950m, 950m), (after.GetProperty("balance").GetDecimal(), after.GetProperty("availableBalance").GetDecimal()));
        Assert.Equal(900m, await BalanceAsync(landlord.Id));
        Assert.Equal(150m, await BalanceAsync(laurasAccount.Id));
    }

    [Fact]
    public async Task Reject_ReleasesTheReservedMoney()
    {
        var (vaultId, iban) = await ActiveVaultAsync();
        var laurasAccount = await PersonalAccountAsync(_laura, 1_000m);
        await WithAccountsAsync(services => services.GetRequiredService<IAccountService>().TransferAsync(laurasAccount.Id, iban, 1_000m, "EUR", Totp));
        var request = await (await As(_jonas).PostAsJsonAsync($"/api/vaults/{vaultId}/withdrawals",
            new { amount = 400m, toIban = "LT121000011101001000", reason = "Repairs", totpCode = Totp })).Content.ReadFromJsonAsync<JsonElement>();

        await As(_tomas).PostAsJsonAsync($"/api/vaults/{vaultId}/withdrawals/{request.GetProperty("id").GetGuid()}/approve", new { decision = "Reject", totpCode = Totp });

        var vault = await As(_tomas).GetFromJsonAsync<JsonElement>($"/api/vaults/{vaultId}");
        Assert.Equal((1_000m, 1_000m), (vault.GetProperty("balance").GetDecimal(), vault.GetProperty("availableBalance").GetDecimal()));
    }

    [Fact]
    public async Task TransferReserved_SameReferenceTwice_PaysOnce()
    {
        var (_, iban) = await ActiveVaultAsync();
        var laurasAccount = await PersonalAccountAsync(_laura, 1_000m);
        var landlord = await PersonalAccountAsync(Guid.NewGuid(), 0m);
        await WithAccountsAsync(services => services.GetRequiredService<IAccountService>().TransferAsync(laurasAccount.Id, iban, 1_000m, "EUR", Totp));
        var vaultAccount = (await WithAccountsAsync(services => services.GetRequiredService<IAccountService>().GetAccountsAsync(_jonas))).Single().Id;
        var reference = Guid.NewGuid();

        await WithAccountsAsync(async services =>
        {
            var gateway = services.GetRequiredService<IVaultAccountGateway>();
            Assert.IsType<AccountServiceVaultGateway>(gateway);
            await gateway.ReserveAsync(vaultAccount, 300m);
            await gateway.TransferReservedAsync(vaultAccount, landlord.Iban, 300m, reference);
            await gateway.TransferReservedAsync(vaultAccount, landlord.Iban, 300m, reference);
            return true;
        });

        Assert.Equal(300m, await BalanceAsync(landlord.Id));
        Assert.Equal(700m, await BalanceAsync(vaultAccount));
    }

    [Fact]
    public async Task Withdrawal_AboveTheVaultsMoney_Is422_InsufficientFunds()
    {
        var (vaultId, _) = await ActiveVaultAsync();

        var response = await As(_jonas).PostAsJsonAsync($"/api/vaults/{vaultId}/withdrawals",
            new { amount = 1m, toIban = "LT121000011101001000", reason = "x", totpCode = Totp });

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("INSUFFICIENT_FUNDS", (await ApiFactory.ReadProblemAsync(response)).GetProperty("code").GetString());
    }
}
