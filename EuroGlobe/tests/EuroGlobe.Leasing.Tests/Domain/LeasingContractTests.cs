using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Tests.Domain;

public sealed class LeasingContractTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FirstBilling = new(2026, 12, 15);

    private static LeasingContract NewContract(int termMonths = 36) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), termMonths, 20_000, 5_620m, 429.00m, CreatedAt);

    private static void PayAll(LeasingContract contract)
    {
        while (!contract.IsFullyPaid)
        {
            contract.RecordPayment();
        }
    }

    /// <summary>A contract in the given state, reached only through the public transitions.</summary>
    private static LeasingContract ContractIn(LeasingState state)
    {
        var contract = NewContract(termMonths: 2);
        switch (state)
        {
            case LeasingState.Active:
                contract.Activate(FirstBilling);
                break;
            case LeasingState.Rejected:
                contract.Reject("Insurer declined");
                break;
            case LeasingState.Closed:
                contract.Activate(FirstBilling);
                PayAll(contract);
                contract.Close();
                break;
        }

        Assert.Equal(state, contract.State);
        return contract;
    }

    [Fact]
    public void NewContract_StartsAsDraft_WithGivenTermsAndNoPayments()
    {
        var (user, account, vehicle) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var contract = new LeasingContract(user, account, vehicle, 36, 20_000, 5_620m, 429.00m, CreatedAt);

        Assert.NotEqual(Guid.Empty, contract.Id);
        Assert.Equal((user, account, vehicle), (contract.UserId, contract.AccountId, contract.VehicleId));
        Assert.Equal((36, 20_000, 5_620m, 429.00m), (contract.TermMonths, contract.AnnualKm, contract.DownPayment, contract.MonthlyFee));
        Assert.Equal(CreatedAt, contract.CreatedAt);
        Assert.Equal(LeasingState.Draft, contract.State);
        Assert.Equal(0, contract.PaymentsMade);
        Assert.False(contract.IsFullyPaid);
        Assert.Null(contract.RejectionReason);
        Assert.Null(contract.BillingAnchor);
        Assert.Null(contract.NextBillingDate);
    }

    public static TheoryData<string, Action> InvalidArguments => new()
    {
        { "userId", () => _ = new LeasingContract(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 36, 20_000, 0m, 429m, CreatedAt) },
        { "accountId", () => _ = new LeasingContract(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), 36, 20_000, 0m, 429m, CreatedAt) },
        { "vehicleId", () => _ = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 36, 20_000, 0m, 429m, CreatedAt) },
        { "termMonths", () => _ = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0, 20_000, 0m, 429m, CreatedAt) },
        { "annualKm", () => _ = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 36, 0, 0m, 429m, CreatedAt) },
        { "downPayment", () => _ = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 36, 20_000, -0.01m, 429m, CreatedAt) },
        { "monthlyFee", () => _ = new LeasingContract(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 36, 20_000, 0m, 0m, CreatedAt) },
    };

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public void NewContract_InvalidArguments_Throw(string parameter, Action create)
    {
        var ex = Assert.ThrowsAny<ArgumentException>(create);

        Assert.Equal(parameter, ex.ParamName);
    }

    [Fact]
    public void Activate_FromDraft_BecomesActiveWithAnchorAndNextBillingDate()
    {
        var contract = NewContract();

        contract.Activate(FirstBilling);

        Assert.Equal(LeasingState.Active, contract.State);
        Assert.Equal(FirstBilling, contract.BillingAnchor);
        Assert.Equal(FirstBilling, contract.NextBillingDate);
        Assert.Equal(0, contract.PaymentsMade);
    }

    [Fact]
    public void Reject_FromDraft_BecomesRejectedAndStoresReason()
    {
        var contract = NewContract();

        contract.Reject("Dealer has no stock");

        Assert.Equal(LeasingState.Rejected, contract.State);
        Assert.Equal("Dealer has no stock", contract.RejectionReason);
        Assert.Null(contract.NextBillingDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Reject_BlankReason_Throws_AndStaysDraft(string? reason)
    {
        var contract = NewContract();

        Assert.ThrowsAny<ArgumentException>(() => contract.Reject(reason!));

        Assert.Equal(LeasingState.Draft, contract.State);
        Assert.Null(contract.RejectionReason);
    }

    [Fact]
    public void RecordPayment_WhenActive_CountsPaymentAndMovesBillingDateToAnchorPlusPayments()
    {
        var contract = NewContract();
        contract.Activate(FirstBilling);

        contract.RecordPayment();
        contract.RecordPayment();

        Assert.Equal(2, contract.PaymentsMade);
        Assert.Equal(FirstBilling.AddMonths(2), contract.NextBillingDate);
        Assert.Equal(FirstBilling, contract.BillingAnchor);
        Assert.Equal(LeasingState.Active, contract.State);
    }

    [Fact]
    public void RecordPayment_AnchoredOn31st_FollowsCalendarMonthsWithoutDrift()
    {
        var contract = NewContract();
        contract.Activate(new DateOnly(2027, 1, 31));

        contract.RecordPayment();
        var afterFirst = contract.NextBillingDate;
        contract.RecordPayment();
        var afterSecond = contract.NextBillingDate;

        Assert.Equal(new DateOnly(2027, 2, 28), afterFirst);
        Assert.Equal(new DateOnly(2027, 3, 31), afterSecond);
    }

    [Fact]
    public void RecordPayment_AfterLastPayment_Throws()
    {
        var contract = NewContract(termMonths: 2);
        contract.Activate(FirstBilling);
        PayAll(contract);

        Assert.True(contract.IsFullyPaid);
        Assert.Null(contract.NextBillingDate);

        var ex = Assert.Throws<InvalidLeasingStateException>(contract.RecordPayment);

        Assert.Equal(2, contract.PaymentsMade);
        Assert.Equal(LeasingState.Active, ex.State);
    }

    [Fact]
    public void Close_WhenActiveAndFullyPaid_BecomesClosed()
    {
        var contract = NewContract(termMonths: 3);
        contract.Activate(FirstBilling);
        PayAll(contract);

        contract.Close();

        Assert.Equal(LeasingState.Closed, contract.State);
        Assert.Equal(3, contract.PaymentsMade);
        Assert.Null(contract.NextBillingDate);
    }

    [Fact]
    public void Close_BeforeFullyPaid_Throws()
    {
        var contract = NewContract(termMonths: 3);
        contract.Activate(FirstBilling);
        contract.RecordPayment();

        Assert.Throws<InvalidLeasingStateException>(contract.Close);

        Assert.Equal(LeasingState.Active, contract.State);
        Assert.Equal(FirstBilling.AddMonths(1), contract.NextBillingDate);
    }

    [Theory]
    [InlineData(LeasingState.Active)]
    [InlineData(LeasingState.Rejected)]
    [InlineData(LeasingState.Closed)]
    public void Activate_WhenNotDraft_Throws(LeasingState state)
    {
        var contract = ContractIn(state);

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.Activate(FirstBilling.AddYears(1)));

        Assert.Equal(state, ex.State);
    }

    [Theory]
    [InlineData(LeasingState.Active)]
    [InlineData(LeasingState.Rejected)]
    [InlineData(LeasingState.Closed)]
    public void Reject_WhenNotDraft_Throws(LeasingState state)
    {
        var contract = ContractIn(state);

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.Reject("Too late"));

        Assert.Equal(state, ex.State);
    }

    [Theory]
    [InlineData(LeasingState.Draft)]
    [InlineData(LeasingState.Rejected)]
    [InlineData(LeasingState.Closed)]
    public void RecordPayment_WhenNotActive_Throws(LeasingState state)
    {
        var contract = ContractIn(state);

        var ex = Assert.Throws<InvalidLeasingStateException>(contract.RecordPayment);

        Assert.Equal(state, ex.State);
    }

    [Theory]
    [InlineData(LeasingState.Draft)]
    [InlineData(LeasingState.Rejected)]
    [InlineData(LeasingState.Closed)]
    public void Close_WhenNotActive_Throws(LeasingState state)
    {
        var contract = ContractIn(state);

        var ex = Assert.Throws<InvalidLeasingStateException>(contract.Close);

        Assert.Equal(state, ex.State);
    }

    [Theory]
    [InlineData(LeasingState.Draft)]
    [InlineData(LeasingState.Active)]
    [InlineData(LeasingState.Rejected)]
    [InlineData(LeasingState.Closed)]
    public void IllegalTransition_LeavesContractUnchanged(LeasingState state)
    {
        var contract = ContractIn(state);
        var before = (contract.State, contract.RejectionReason, contract.PaymentsMade, contract.BillingAnchor, contract.NextBillingDate);
        Action illegal = state switch
        {
            LeasingState.Draft => contract.Close,
            LeasingState.Active => () => contract.Reject("Too late"),
            LeasingState.Rejected => () => contract.Activate(FirstBilling),
            _ => contract.RecordPayment,
        };

        Assert.Throws<InvalidLeasingStateException>(illegal);

        Assert.Equal(before, (contract.State, contract.RejectionReason, contract.PaymentsMade, contract.BillingAnchor, contract.NextBillingDate));
    }

    [Fact]
    public void InvalidStateException_CarriesCodeStateAndAction()
    {
        var contract = ContractIn(LeasingState.Rejected);

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.Activate(FirstBilling));

        Assert.Equal("INVALID_LEASING_STATE", ex.Code);
        Assert.Equal(LeasingState.Rejected, ex.State);
        Assert.Equal("activate", ex.Action);
        Assert.Equal("Cannot activate: the leasing contract is Rejected.", ex.Message);
        Assert.IsAssignableFrom<LeasingException>(ex);
    }
}
