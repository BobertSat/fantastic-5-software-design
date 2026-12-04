using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Tests.Services;

// Other modules only see AccountOperationException.Code, so every failure must carry the right one.
public class ErrorCodeTests
{
    private readonly ServiceEnv _env = new();
    private AccountService Service => _env.Service;

    private static async Task AssertCodeAsync(string code, Func<Task> act)
        => Assert.Equal(code, (await Assert.ThrowsAnyAsync<AccountOperationException>(act)).Code);

    [Fact]
    public async Task UnknownAccount_IsAccountNotFound()
    {
        await AssertCodeAsync(AccountOperationException.AccountNotFound, () => Service.DebitAsync(Guid.NewGuid(), 1m, "x"));
        await AssertCodeAsync(AccountOperationException.AccountNotFound,
            () => Service.TransferAsync(Guid.NewGuid(), TestData.ExternalIban, 1m, "EUR", "123456"));
    }

    [Fact]
    public async Task InvalidAmount_IsValidationFailed()
    {
        var acc = await _env.NewAccountAsync(100m);

        await AssertCodeAsync(AccountOperationException.ValidationFailed, () => Service.DebitAsync(acc.Id, 0m, "x"));
        await AssertCodeAsync(AccountOperationException.ValidationFailed,
            () => Service.TransferAsync(acc.Id, TestData.ExternalIban, 0m, "EUR", "123456"));
    }

    [Fact]
    public async Task NotEnoughMoney_IsInsufficientFunds_ForDebitsTransfersAndPayouts()
    {
        var acc = await _env.NewAccountAsync(10m);

        await AssertCodeAsync(AccountOperationException.InsufficientFunds, () => Service.DebitAsync(acc.Id, 11m, "x"));
        await AssertCodeAsync(AccountOperationException.InsufficientFunds,
            () => Service.TransferAsync(acc.Id, TestData.ExternalIban, 11m, "EUR", "123456"));
        await AssertCodeAsync(AccountOperationException.InsufficientFunds,
            () => Service.TransferReservedAsync(acc.Id, TestData.ExternalIban, 1m, Guid.NewGuid()));
    }

    [Fact]
    public async Task BlockedAccount_IsAccountNotActive()
    {
        var acc = await _env.NewAccountAsync(100m);
        acc.Block();

        await AssertCodeAsync(AccountOperationException.AccountNotActive, () => Service.DebitAsync(acc.Id, 1m, "x"));
        await AssertCodeAsync(AccountOperationException.AccountNotActive,
            () => Service.TransferAsync(acc.Id, TestData.ExternalIban, 1m, "EUR", "123456"));
    }

    [Fact]
    public async Task WrongTotp_IsTransferForbidden()
    {
        var acc = await _env.NewAccountAsync(100m);
        _env.Sca.Result = false;

        await AssertCodeAsync(AccountOperationException.TransferForbidden,
            () => Service.TransferAsync(acc.Id, TestData.ExternalIban, 1m, "EUR", "000000"));
    }

    [Fact]
    public async Task GroupAccount_IsGroupAccountDebit()
    {
        var group = await Service.OpenGroupAccountAsync(Guid.NewGuid(), "EUR");
        await Service.CreditAsync(group.Id, 10m, "deposit");

        await AssertCodeAsync(AccountOperationException.GroupAccountDebit, () => Service.DebitAsync(group.Id, 1m, "x"));
    }

    [Fact]
    public async Task SepaInAnotherCurrency_IsTransferRejected()
    {
        var acc = await _env.NewAccountAsync(100m, "USD");

        await AssertCodeAsync(AccountOperationException.TransferRejected,
            () => Service.TransferAsync(acc.Id, TestData.ExternalIban, 1m, "USD", "123456"));
    }
}
