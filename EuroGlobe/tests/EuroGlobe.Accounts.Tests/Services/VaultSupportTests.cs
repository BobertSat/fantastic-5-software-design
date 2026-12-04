using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Accounts.Transfers;

namespace EuroGlobe.Accounts.Tests.Services;

public class VaultSupportTests
{
    private readonly ServiceEnv _env = new();
    private AccountService Service => _env.Service;

    private async Task<IndividualAccount> VaultAccountAsync(decimal funds, decimal reserved)
    {
        var account = await _env.NewAccountAsync(funds);
        account.Reserve(reserved);
        return account;
    }

    [Fact]
    public async Task OpenGroupAccount_ReturnsAnEmptyGroupAccountForTheOwner()
    {
        var owner = Guid.NewGuid();

        var account = await Service.OpenGroupAccountAsync(owner, "eur");

        Assert.Equal(owner, account.OwnerId);
        Assert.Equal("Group", account.Type);
        Assert.Equal("EUR", account.Currency);
        Assert.Equal(0m, account.Balance);
        Assert.True(IbanGenerator.IsValid(account.Iban));
        Assert.Contains(_env.Audit.Entries, e => e.Action == "ACCOUNT_CREATED" && e.EntityId == account.Id.ToString());
    }

    [Fact]
    public async Task TransferReserved_PaysOutReservedMoney_WithoutTotp()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 100m);
        var to = await _env.NewAccountAsync();
        var reference = Guid.NewGuid();

        var id = await Service.TransferReservedAsync(vault.Id, to.Iban, 40m, reference);

        Assert.Equal(reference, id);
        Assert.Equal(60m, vault.Balance);
        Assert.Equal(60m, vault.ReservedAmount);
        Assert.Equal(40m, to.Balance);
        Assert.Equal(0, _env.Sca.Calls);
        Assert.Equal(reference, Assert.Single(await _env.Ledger.ListByAccountAsync(vault.Id)).Reference);
        Assert.Equal(reference, Assert.Single(await _env.Ledger.ListByAccountAsync(to.Id)).Reference);
    }

    [Fact]
    public async Task TransferReserved_ToAnExternalIban_GoesOverSepa()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 50m);

        await Service.TransferReservedAsync(vault.Id, TestData.ExternalIban, 50m, Guid.NewGuid());

        Assert.Equal(50m, vault.Balance);
        Assert.Equal(0m, vault.ReservedAmount);
    }

    [Fact]
    public async Task TransferReserved_SameReferenceTwice_PaysOnce()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 80m);
        var to = await _env.NewAccountAsync();
        var reference = Guid.NewGuid();

        await Service.TransferReservedAsync(vault.Id, to.Iban, 40m, reference);
        var second = await Service.TransferReservedAsync(vault.Id, to.Iban, 40m, reference);

        Assert.Equal(reference, second);
        Assert.Equal(60m, vault.Balance);
        Assert.Equal(40m, vault.ReservedAmount);
        Assert.Equal(40m, to.Balance);
    }

    [Fact]
    public async Task TransferReserved_SameReferenceInParallel_PaysOnce()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 100m);
        var reference = Guid.NewGuid();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            Task.Run(() => Service.TransferReservedAsync(vault.Id, TestData.ExternalIban, 40m, reference))));

        Assert.Equal(60m, vault.Balance);
        Assert.Single(await _env.Ledger.ListByAccountAsync(vault.Id));
    }

    [Fact]
    public async Task TransferReserved_MoreThanReserved_IsUnprocessable_AndNothingMoves()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 30m);

        await TestData.AssertTransferFailsAsync(TransferFailure.Unprocessable,
            () => Service.TransferReservedAsync(vault.Id, TestData.ExternalIban, 30.01m, Guid.NewGuid()));

        Assert.Equal(100m, vault.Balance);
        Assert.Equal(30m, vault.ReservedAmount);
    }

    [Fact]
    public async Task TransferReserved_RejectedBySepa_RestoresBalanceAndReservation()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 40m);
        _env.Sepa.RejectRule = _ => true;

        await TestData.AssertTransferFailsAsync(TransferFailure.Unprocessable,
            () => Service.TransferReservedAsync(vault.Id, TestData.ExternalIban, 40m, Guid.NewGuid()));

        Assert.Equal(100m, vault.Balance);
        Assert.Equal(40m, vault.ReservedAmount);
    }

    [Fact]
    public async Task TransferReserved_FromUnknownAccount_IsNotFound()
        => await TestData.AssertTransferFailsAsync(TransferFailure.NotFound,
            () => Service.TransferReservedAsync(Guid.NewGuid(), TestData.ExternalIban, 10m, Guid.NewGuid()));

    [Fact]
    public async Task TransferReserved_ToAnInvalidIban_IsValidationFailure()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 40m);

        await TestData.AssertTransferFailsAsync(TransferFailure.ValidationFailed,
            () => Service.TransferReservedAsync(vault.Id, "NOT-AN-IBAN", 10m, Guid.NewGuid()));
    }

    [Fact]
    public async Task NormalTransfer_StillCannotSpendReservedMoney()
    {
        var vault = await VaultAccountAsync(funds: 100m, reserved: 100m);

        await TestData.AssertTransferFailsAsync(TransferFailure.Unprocessable,
            () => Service.TransferAsync(vault.Id, TestData.ExternalIban, 10m, "EUR", "123456"));
    }
}
