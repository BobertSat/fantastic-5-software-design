using System.Net.Http.Json;
using System.Text.Json;

namespace EuroGlobe.Accounts.Tests.Postgres;

// SCR-05 with real vaults, accounts and dashboard: a shared vault is in every member's composite balance (ADR-A005).
[Collection(PostgresCollection.Name)]
public class VaultCompositeBalanceTests(PostgresFixture postgres)
{
    private static async Task<(decimal Total, List<string?> Names)> AccountsAsync(HttpClient client)
    {
        var dashboard = await client.GetFromJsonAsync<JsonElement>("/api/dashboard");
        var accounts = dashboard.GetProperty("accounts");
        var total = Assert.Single(accounts.GetProperty("totals").EnumerateArray()).GetProperty("balance").GetDecimal();
        return (total, accounts.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToList());
    }

    [Fact]
    public async Task VaultMoney_IsInTheCreatorsAndTheMembersTotal_Once()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var jonas = await Onboarding.OnboardAsync(api, "jonas@example.com");
        var laura = await Onboarding.OnboardAsync(api, "laura@example.com");
        var tomas = await Onboarding.OnboardAsync(api, "tomas@example.com"); // a vault needs 3 members
        var jonasAccount = await Onboarding.PrimaryAccountAsync(jonas.Client);
        var lauraAccount = await Onboarding.PrimaryAccountAsync(laura.Client);
        await DepositAsync(jonas.Client, jonasAccount, 100m);
        await DepositAsync(laura.Client, lauraAccount, 20m);

        // Laura is only invited: the vault has no money yet and isn't in her accounts.
        var vault = await Onboarding.JsonAsync(await jonas.Client.PostAsJsonAsync("/api/vaults",
            new { name = "Flat Vilnius Vault", currency = "EUR", members = new[] { laura.UserId, tomas.UserId }, threshold = 2 }));
        var vaultId = vault.GetProperty("id").GetGuid();
        var invited = await AccountsAsync(laura.Client);
        Assert.Equal(20m, invited.Total);
        Assert.Equal([null], invited.Names);

        await Onboarding.JsonAsync(await laura.Client.PostAsync($"/api/vaults/{vaultId}/invitations/accept", null));
        await Onboarding.JsonAsync(await tomas.Client.PostAsync($"/api/vaults/{vaultId}/invitations/accept", null));
        await Onboarding.JsonAsync(await jonas.Client.PostAsync($"/api/vaults/{vaultId}/finalize", null));
        var vaultAccount = (await jonas.Client.GetFromJsonAsync<List<JsonElement>>("/api/accounts"))!
            .Single(a => a.GetProperty("type").GetString() == "Group");
        await DepositAsync(jonas.Client, vaultAccount.GetProperty("id").GetGuid(), 1230m);

        var creator = await AccountsAsync(jonas.Client);
        var member = await AccountsAsync(laura.Client);
        Assert.Equal(1330m, creator.Total);
        Assert.Equal([null, "Flat Vilnius Vault"], creator.Names);
        Assert.Equal(1250m, member.Total);
        Assert.Equal([null, "Flat Vilnius Vault"], member.Names);

        // Seeing the vault doesn't make Laura its account's owner.
        Assert.Equal(lauraAccount, Assert.Single((await laura.Client.GetFromJsonAsync<List<JsonElement>>("/api/accounts"))!).GetProperty("id").GetGuid());
    }

    private static async Task DepositAsync(HttpClient client, Guid accountId, decimal amount)
        => await Onboarding.JsonAsync(await client.PostAsJsonAsync($"/api/admin/accounts/{accountId}/deposit", new { amount }));
}
