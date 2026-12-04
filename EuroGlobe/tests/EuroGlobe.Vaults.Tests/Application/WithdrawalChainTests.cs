using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Tests.TestDoubles;

namespace EuroGlobe.Vaults.Tests.Application;

public sealed class WithdrawalChainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string ToIban = "LT121000011101001000";
    private readonly Guid _jonas = Guid.NewGuid();
    private readonly Guid _laura = Guid.NewGuid();
    private readonly Guid _tomas = Guid.NewGuid();
    private readonly FailingVaultAccountGateway _gateway = new(new InMemoryVaultAccountGateway());

    private async Task<Vault> ActiveVaultAsync(decimal balance = 1_850m, int threshold = 2)
    {
        var vault = Vault.Create("Flat Vilnius Rent", "EUR", _jonas, threshold, [_laura, _tomas], 10, Now);
        vault.Accept(_laura, Now);
        vault.Accept(_tomas, Now);
        var account = await _gateway.OpenGroupAccountAsync(_jonas, "EUR");
        await _gateway.DepositAsync(account.AccountId, balance);
        vault.Finalize(_jonas, account.AccountId, account.Iban, Now);
        return vault;
    }

    private async Task<WithdrawalRequest> ReservedRequestAsync(Vault vault, decimal amount = 900m)
    {
        var request = WithdrawalRequest.Create(vault.Id, _jonas, amount, ToIban, "Rent", Now, TimeSpan.FromHours(24));
        await _gateway.ReserveAsync(vault.AccountId!.Value, amount);
        return request;
    }

    private static WithdrawalChainContext Context(Vault vault, WithdrawalRequest request) => new(vault, request);

    private async Task<ChainResult> RunAsync(Vault vault, WithdrawalRequest request) =>
        await new WithdrawalChain(_gateway).RunAsync(vault, request);

    [Fact]
    public async Task Balance_VaultNotActive_Stops()
    {
        var vault = Vault.Create("Fund", "EUR", _jonas, 2, [_laura], 10, Now);
        var request = WithdrawalRequest.Create(vault.Id, _jonas, 1m, ToIban, "x", Now, TimeSpan.FromHours(1));

        var result = await new BalanceValidator(_gateway).HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.Equal((false, nameof(BalanceValidator), "The vault is not active."), (result.Succeeded, result.StoppedBy, result.Reason));
        Assert.Empty(_gateway.Calls);
    }

    [Fact]
    public async Task Balance_ReservedBelowAmount_Stops()
    {
        var vault = await ActiveVaultAsync();
        var request = WithdrawalRequest.Create(vault.Id, _jonas, 900m, ToIban, "Rent", Now, TimeSpan.FromHours(24));
        await _gateway.ReserveAsync(vault.AccountId!.Value, 899.99m);

        var result = await new BalanceValidator(_gateway).HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("Insufficient reserved funds: 900.00 needed, 899.99 reserved.", result.Reason);
    }

    [Fact]
    public async Task Balance_AccountUnreadable_Stops()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        _gateway.Failing.Add("Read");

        var result = await new BalanceValidator(_gateway).HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.StartsWith("The vault's account could not be read", result.Reason);
    }

    [Fact]
    public async Task Balance_Enough_PassesOn()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);

        Assert.Equal(ChainResult.Passed, await new BalanceValidator(_gateway).HandleAsync(Context(vault, request), CancellationToken.None));
    }

    [Fact]
    public async Task Signature_BelowThreshold_Stops()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);

        var result = await new SignatureValidator().HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.Equal((nameof(SignatureValidator), "1 of 2 required approvals from active members."), (result.StoppedBy, result.Reason));
    }

    [Fact]
    public async Task Signature_VotesFromNonActiveMembers_AreNotCounted()
    {
        var vault = Vault.Create("Fund", "EUR", _jonas, 2, [_laura, _tomas, Guid.NewGuid()], 10, Now);
        vault.Accept(_laura, Now);
        vault.Accept(_tomas, Now);
        var account = await _gateway.OpenGroupAccountAsync(_jonas, "EUR");
        vault.Finalize(_jonas, account.AccountId, account.Iban, Now);
        var request = WithdrawalRequest.Create(vault.Id, _jonas, 1m, ToIban, "x", Now, TimeSpan.FromHours(1));
        request.Approve(vault.Members[^1].UserId, Now);
        request.Approve(Guid.NewGuid(), Now);

        var result = await new SignatureValidator().HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Signature_RejectVotesAreNotCounted()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        request.Reject(_laura, Now);

        var result = await new SignatureValidator().HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.Equal("1 of 2 required approvals from active members.", result.Reason);
    }

    [Fact]
    public async Task Signature_AtThreshold_PassesOn()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        request.Approve(_laura, Now);

        Assert.True((await new SignatureValidator().HandleAsync(Context(vault, request), CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task Execute_TransfersReserved_WithTheRequestIdAsReference()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);

        var result = await new ExecutePaymentHandler(_gateway).HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(new VaultPayout(vault.AccountId!.Value, ToIban, 900m, request.Id), Assert.Single(_gateway.Inner.Payouts));
        Assert.Equal(950m, await _gateway.GetBalanceAsync(vault.AccountId.Value));
    }

    [Fact]
    public async Task Execute_GatewayRefuses_StopsWithItsReason()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        _gateway.Failing.Add("Transfer");

        var result = await new ExecutePaymentHandler(_gateway).HandleAsync(Context(vault, request), CancellationToken.None);

        Assert.Equal((nameof(ExecutePaymentHandler), "The payment was refused: Transfer failed in the test."), (result.StoppedBy, result.Reason));
        Assert.Empty(_gateway.Inner.Payouts);
    }

    [Fact]
    public async Task Execute_UnexpectedError_Propagates()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        _gateway.Crashing.Add("Transfer");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExecutePaymentHandler(_gateway).HandleAsync(Context(vault, request), CancellationToken.None));
    }

    [Fact]
    public async Task Chain_AllPass_PaysOnce_InTheOrderBalanceSignatureExecute()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        request.Approve(_laura, Now);
        var callsBefore = _gateway.Calls.Count;

        var result = await RunAsync(vault, request);

        Assert.Equal(ChainResult.Passed, result);
        Assert.Single(_gateway.Inner.Payouts);
        Assert.Equal(new[] { "Read", "Read", "Transfer" }, _gateway.Calls.Skip(callsBefore));
        Assert.Equal(WithdrawalStatus.Pending, request.Status);
    }

    [Fact]
    public async Task Chain_BalanceFails_SignatureAndPaymentDoNotRun()
    {
        var vault = await ActiveVaultAsync(balance: 100m);
        var request = WithdrawalRequest.Create(vault.Id, _jonas, 900m, ToIban, "Rent", Now, TimeSpan.FromHours(24));
        request.Approve(_laura, Now);

        var result = await RunAsync(vault, request);

        Assert.Equal(nameof(BalanceValidator), result.StoppedBy);
        Assert.DoesNotContain("Transfer", _gateway.Calls);
    }

    [Fact]
    public async Task Chain_SignatureFails_PaymentDoesNotRun()
    {
        var vault = await ActiveVaultAsync(threshold: 3);
        var request = await ReservedRequestAsync(vault);
        request.Approve(_laura, Now);

        var result = await RunAsync(vault, request);

        Assert.Equal((nameof(SignatureValidator), "2 of 3 required approvals from active members."), (result.StoppedBy, result.Reason));
        Assert.Empty(_gateway.Inner.Payouts);
    }

    [Fact]
    public async Task Chain_PaymentRefused_StopsAtTheLastLink()
    {
        var vault = await ActiveVaultAsync();
        var request = await ReservedRequestAsync(vault);
        request.Approve(_laura, Now);
        _gateway.Failing.Add("Transfer");

        Assert.Equal(nameof(ExecutePaymentHandler), (await RunAsync(vault, request)).StoppedBy);
    }

    [Fact]
    public async Task Chain_RequestOfAnotherVault_Throws()
    {
        var vault = await ActiveVaultAsync();
        var other = WithdrawalRequest.Create(Guid.NewGuid(), _jonas, 1m, ToIban, "x", Now, TimeSpan.FromHours(1));

        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(vault, other));
    }
}
