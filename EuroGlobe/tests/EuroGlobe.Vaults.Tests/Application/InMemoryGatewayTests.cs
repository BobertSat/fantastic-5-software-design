using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Tests.Application;

public sealed class InMemoryGatewayTests
{
    private readonly InMemoryVaultAccountGateway _gateway = new();

    private async Task<Guid> FundedAsync(decimal balance)
    {
        var account = await _gateway.OpenGroupAccountAsync(Guid.NewGuid(), "EUR");
        await _gateway.DepositAsync(account.AccountId, balance);
        return account.AccountId;
    }

    private static async Task<string> CodeOf(Func<Task> action) =>
        (await Assert.ThrowsAsync<VaultAccountException>(action)).Code;

    [Fact]
    public async Task Open_GivesValidUniqueIbans_AndEmptyAccounts()
    {
        var first = await _gateway.OpenGroupAccountAsync(Guid.NewGuid(), "EUR");
        var second = await _gateway.OpenGroupAccountAsync(Guid.NewGuid(), "EUR");

        Assert.True(Iban.IsValid(first.Iban));
        Assert.NotEqual(first.Iban, second.Iban);
        Assert.NotEqual(first.AccountId, second.AccountId);
        Assert.Equal(0m, await _gateway.GetBalanceAsync(first.AccountId));
    }

    [Fact]
    public async Task Reserve_LowersAvailable_NotBalance()
    {
        var account = await FundedAsync(1_850m);

        await _gateway.ReserveAsync(account, 900m);

        Assert.Equal((1_850m, 950m), (await _gateway.GetBalanceAsync(account), await _gateway.GetAvailableBalanceAsync(account)));
    }

    [Fact]
    public async Task Reserve_AboveAvailable_IsInsufficientFunds()
    {
        var account = await FundedAsync(100m);
        await _gateway.ReserveAsync(account, 60m);

        Assert.Equal(VaultAccountException.InsufficientFunds, await CodeOf(() => _gateway.ReserveAsync(account, 40.01m)));
        Assert.Equal(40m, await _gateway.GetAvailableBalanceAsync(account));
    }

    [Fact]
    public async Task Release_GivesItBack_ButNotMoreThanReserved()
    {
        var account = await FundedAsync(100m);
        await _gateway.ReserveAsync(account, 60m);

        await _gateway.ReleaseAsync(account, 60m);

        Assert.Equal(100m, await _gateway.GetAvailableBalanceAsync(account));
        Assert.Equal(VaultAccountException.InvalidAmount, await CodeOf(() => _gateway.ReleaseAsync(account, 0.01m)));
    }

    [Fact]
    public async Task TransferReserved_ReducesBalanceAndReserved_AndRecordsTheReference()
    {
        var account = await FundedAsync(1_850m);
        await _gateway.ReserveAsync(account, 900m);
        var reference = Guid.NewGuid();

        await _gateway.TransferReservedAsync(account, "LT127044000123456789", 900m, reference);

        Assert.Equal((950m, 950m), (await _gateway.GetBalanceAsync(account), await _gateway.GetAvailableBalanceAsync(account)));
        Assert.Equal(new VaultPayout(account, "LT127044000123456789", 900m, reference), Assert.Single(_gateway.Payouts));
    }

    [Fact]
    public async Task TransferReserved_MoreThanReserved_IsRefused_AndNothingMoves()
    {
        var account = await FundedAsync(1_000m);
        await _gateway.ReserveAsync(account, 100m);

        Assert.Equal(VaultAccountException.InsufficientFunds,
            await CodeOf(() => _gateway.TransferReservedAsync(account, "LT127044000123456789", 100.01m, Guid.NewGuid())));
        Assert.Empty(_gateway.Payouts);
        Assert.Equal(1_000m, await _gateway.GetBalanceAsync(account));
    }

    [Fact]
    public async Task UnknownAccount_IsAccountNotFound()
    {
        var unknown = Guid.NewGuid();

        Assert.Equal(VaultAccountException.AccountNotFound, await CodeOf(() => _gateway.GetBalanceAsync(unknown)));
        Assert.Equal(VaultAccountException.AccountNotFound, await CodeOf(() => _gateway.ReserveAsync(unknown, 1m)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.001)]
    public async Task InvalidAmount_IsRefused(decimal amount)
    {
        var account = await FundedAsync(10m);

        Assert.Equal(VaultAccountException.InvalidAmount, await CodeOf(() => _gateway.DepositAsync(account, amount)));
    }
}
