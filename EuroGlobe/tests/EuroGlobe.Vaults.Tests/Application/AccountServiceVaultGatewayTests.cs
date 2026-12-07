using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Tests.TestDoubles;

namespace EuroGlobe.Vaults.Tests.Application;

public sealed class AccountServiceVaultGatewayTests
{
    private readonly StubAccountService _accounts = new();
    private readonly AccountServiceVaultGateway _gateway;
    private readonly Guid _account = Guid.NewGuid();

    public AccountServiceVaultGatewayTests() => _gateway = new AccountServiceVaultGateway(_accounts);

    [Fact]
    public async Task Open_ReturnsTheGroupAccountsIdAndIban()
    {
        var owner = Guid.NewGuid();

        var account = await _gateway.OpenGroupAccountAsync(owner, "EUR");

        Assert.Equal(new VaultAccount(_accounts.GroupAccount.Id, _accounts.GroupAccount.Iban), account);
        Assert.Equal($"open {owner} EUR", Assert.Single(_accounts.Calls));
    }

    [Fact]
    public async Task Balances_ComeFromTheAccount()
    {
        Assert.Equal(1_850m, await _gateway.GetBalanceAsync(_account));
        Assert.Equal(950m, await _gateway.GetAvailableBalanceAsync(_account));
    }

    [Fact]
    public async Task ReserveAndRelease_PassThrough()
    {
        await _gateway.ReserveAsync(_account, 900m);
        await _gateway.ReleaseAsync(_account, 900m);

        Assert.Equal(new[] { $"reserve {_account} 900", $"release {_account} 900" }, _accounts.Calls);
    }

    [Fact]
    public async Task TransferReserved_PassesTheRequestIdAsReference()
    {
        var request = Guid.NewGuid();

        await _gateway.TransferReservedAsync(_account, "LT127044000123456789", 900m, request);

        Assert.Equal($"transfer {_account} LT127044000123456789 900 {request}", Assert.Single(_accounts.Calls));
    }

    [Theory]
    [InlineData(AccountOperationException.InsufficientFunds, VaultAccountException.InsufficientFunds)]
    [InlineData(AccountOperationException.AccountNotFound, VaultAccountException.AccountNotFound)]
    [InlineData(AccountOperationException.ValidationFailed, VaultAccountException.InvalidAmount)]
    [InlineData(AccountOperationException.AccountNotActive, AccountOperationException.AccountNotActive)]
    [InlineData(AccountOperationException.TransferRejected, AccountOperationException.TransferRejected)]
    [InlineData(AccountOperationException.ConcurrentUpdate, AccountOperationException.ConcurrentUpdate)]
    public async Task AccountErrors_BecomeVaultAccountExceptions_WithTheirCode(string accountCode, string vaultCode)
    {
        _accounts.Failure = new AccountOperationException(accountCode, "Refused by the account.");

        var calls = new Func<Task>[]
        {
            () => _gateway.OpenGroupAccountAsync(Guid.NewGuid(), "EUR"),
            () => _gateway.GetBalanceAsync(_account),
            () => _gateway.GetAvailableBalanceAsync(_account),
            () => _gateway.ReserveAsync(_account, 1m),
            () => _gateway.ReleaseAsync(_account, 1m),
            () => _gateway.TransferReservedAsync(_account, "LT121000011101001000", 1m, Guid.NewGuid()),
        };

        foreach (var call in calls)
        {
            var ex = await Assert.ThrowsAsync<VaultAccountException>(call);
            Assert.Equal((vaultCode, "Refused by the account."), (ex.Code, ex.Message));
        }
    }

    [Fact]
    public async Task UnexpectedException_IsNotSwallowed()
    {
        _accounts.Failure = new InvalidOperationException("Cannot release more than is reserved.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _gateway.ReleaseAsync(_account, 1m));
    }
}
