using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class LeasingFacadeTests
{
    private readonly List<string> _calls = [];
    private readonly FakeAccountService _accounts;
    private readonly FakeInsuranceService _insurer;
    private readonly FakeDealerService _dealer;
    private readonly LeasingFacade _facade;
    private readonly Guid _accountId;
    private readonly Vehicle _vehicle = new() { Model = "Audi Q4 45 e-tron", Price = 56_200m, Stock = 3 };
    private readonly LeasingContract _contract;

    public LeasingFacadeTests()
    {
        _accounts = new FakeAccountService(_calls);
        _insurer = new FakeInsuranceService(_calls);
        _dealer = new FakeDealerService(_calls);
        _facade = new LeasingFacade(_accounts, _insurer, _dealer);
        _accountId = _accounts.AddAccount(Guid.NewGuid(), 10_000m);
        _contract = TestContracts.New(accountId: _accountId, vehicleId: _vehicle.Id);
    }

    private Task<ApprovalDecision> Approve() => _facade.ApproveLeasingAsync(_contract, _vehicle);

    [Fact]
    public async Task AllChecksPass_IsApproved()
    {
        var decision = await Approve();

        Assert.True(decision.Approved);
        Assert.Null(decision.Reason);
    }

    [Fact]
    public async Task ChecksRun_InOrderBalanceInsurerDealer()
    {
        await Approve();

        Assert.Equal(new[] { "balance", "insurer", "dealer" }, _calls);
    }

    // The spec example needs 5,620.00 down + 428.42 for payment 1 = 6,048.42.
    [Theory]
    [InlineData(6_048.41)]
    [InlineData(428.42)]
    [InlineData(0)]
    public async Task BalanceBelowDownPaymentPlusFirstPayment_IsRejected_AndNoLaterCheckRuns(decimal balance)
    {
        _accounts.SetBalance(_accountId, balance);

        var decision = await Approve();

        Assert.False(decision.Approved);
        Assert.Equal("Insufficient balance for the down payment and first payment", decision.Reason);
        Assert.Equal(new[] { "balance" }, _calls);
    }

    [Fact]
    public async Task BalanceExactlyDownPaymentPlusFirstPayment_IsEnough()
    {
        _accounts.SetBalance(_accountId, 6_048.42m);

        Assert.True((await Approve()).Approved);
    }

    [Fact]
    public async Task ZeroDownPayment_OnlyTheFirstPaymentIsNeeded()
    {
        var contract = TestContracts.New(accountId: _accountId, vehicleId: _vehicle.Id, downPayment: 0m);
        _accounts.SetBalance(_accountId, 428.42m);

        Assert.True((await _facade.ApproveLeasingAsync(contract, _vehicle)).Approved);
    }

    [Fact]
    public async Task InsurerDeclines_IsRejectedWithItsReason_AndDealerIsNotAsked()
    {
        _insurer.Result = CheckResult.Fail("Insurer declined: test");

        var decision = await Approve();

        Assert.False(decision.Approved);
        Assert.Equal("Insurer declined: test", decision.Reason);
        Assert.Equal(new[] { "balance", "insurer" }, _calls);
    }

    [Fact]
    public async Task DealerHasNoCar_IsRejectedWithItsReason()
    {
        _dealer.Result = CheckResult.Fail("Dealer: test");

        var decision = await Approve();

        Assert.False(decision.Approved);
        Assert.Equal("Dealer: test", decision.Reason);
        Assert.Equal(new[] { "balance", "insurer", "dealer" }, _calls);
    }

    [Fact]
    public async Task Approval_ChangesNothing_AndMovesNoMoney()
    {
        await Approve();

        Assert.Equal(LeasingState.Draft, _contract.State);
        Assert.Equal(0, _contract.PaymentsMade);
        Assert.Empty(_accounts.Debits);
        Assert.Equal(10_000m, _accounts.BalanceOf(_accountId));
    }

    [Fact]
    public async Task VehicleNotOnContract_Throws()
    {
        var other = new Vehicle { Model = "Other", Price = 1m, Stock = 1 };

        await Assert.ThrowsAsync<ArgumentException>(() => _facade.ApproveLeasingAsync(_contract, other));
        Assert.Empty(_calls);
    }
}
