using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests.Domain;

public sealed class LeasingContractTests
{
    private static readonly DateTimeOffset CreatedAt = TestContracts.CreatedAt;
    private static readonly DateOnly FirstBilling = new(2026, 12, 15);

    private static LeasingContract NewContract(int termMonths = 36) => TestContracts.New(termMonths);

    // Pays on the billing dates, the way the job does.
    private static void PayAll(LeasingContract contract)
    {
        while (!contract.IsFullyPaid)
        {
            contract.RecordPayment(contract.NextBillingDate!.Value);
        }
    }

    // Reaches the state only through the public transitions.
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

    private static LeasingContract Create(
        Guid? userId = null,
        Guid? accountId = null,
        Guid? vehicleId = null,
        int termMonths = 36,
        int annualKm = 20_000,
        decimal vehiclePrice = 56_200m,
        decimal downPayment = 0m,
        decimal residualValue = 39_340m,
        BaseInsuranceType baseInsurance = BaseInsuranceType.FullKasko,
        decimal insuranceMonthlyPrice = 60m,
        decimal monthlyFee = 429m) =>
        new(userId ?? Guid.NewGuid(), accountId ?? Guid.NewGuid(), vehicleId ?? Guid.NewGuid(), termMonths, annualKm,
            vehiclePrice, downPayment, residualValue, baseInsurance, true, false, insuranceMonthlyPrice, monthlyFee, CreatedAt);

    [Fact]
    public void NewContract_StartsAsDraft_WithGivenTermsAndNoPayments()
    {
        var (user, account, vehicle) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var contract = new LeasingContract(user, account, vehicle, 36, 20_000, 56_200m, 5_620m, 39_340m,
            BaseInsuranceType.Franchise, true, true, 63m, 431.42m, CreatedAt);

        Assert.NotEqual(Guid.Empty, contract.Id);
        Assert.Equal((user, account, vehicle), (contract.UserId, contract.AccountId, contract.VehicleId));
        Assert.Equal((36, 20_000), (contract.TermMonths, contract.AnnualKm));
        Assert.Equal((56_200m, 5_620m, 39_340m), (contract.VehiclePrice, contract.DownPayment, contract.ResidualValue));
        Assert.Equal((BaseInsuranceType.Franchise, true, true, 63m),
            (contract.BaseInsurance, contract.HasExtendedWarranty, contract.HasTravelCoverage, contract.InsuranceMonthlyPrice));
        Assert.Equal(431.42m, contract.MonthlyFee);
        Assert.Equal(CreatedAt, contract.CreatedAt);
        Assert.Equal(LeasingState.Draft, contract.State);
        Assert.Equal(0, contract.PaymentsMade);
        Assert.False(contract.IsFullyPaid);
        Assert.Null(contract.RejectionReason);
        Assert.Null(contract.BillingAnchor);
        Assert.Null(contract.NextBillingDate);
        Assert.Null(contract.LastPaymentOn);
    }

    public static TheoryData<string, Action> InvalidArguments => new()
    {
        { "userId", () => Create(userId: Guid.Empty) },
        { "accountId", () => Create(accountId: Guid.Empty) },
        { "vehicleId", () => Create(vehicleId: Guid.Empty) },
        { "termMonths", () => Create(termMonths: 0) },
        { "annualKm", () => Create(annualKm: 0) },
        { "vehiclePrice", () => Create(vehiclePrice: 0m) },
        { "downPayment", () => Create(downPayment: -0.01m) },
        { "downPayment", () => Create(downPayment: 16_860.01m) },
        { "residualValue", () => Create(residualValue: -0.01m) },
        { "baseInsurance", () => Create(baseInsurance: (BaseInsuranceType)99) },
        { "insuranceMonthlyPrice", () => Create(insuranceMonthlyPrice: 0m) },
        { "monthlyFee", () => Create(monthlyFee: 0m) },
    };

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public void NewContract_InvalidArguments_Throw(string parameter, Action create)
    {
        var ex = Assert.ThrowsAny<ArgumentException>(create);

        Assert.Equal(parameter, ex.ParamName);
    }

    [Fact]
    public void NewContract_DownPaymentUpToPriceMinusResidual_IsAllowed()
    {
        var contract = Create(downPayment: 16_860m);

        Assert.Equal(16_860m, contract.DownPayment);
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

        contract.RecordPayment(FirstBilling);
        contract.RecordPayment(FirstBilling.AddMonths(1));

        Assert.Equal(2, contract.PaymentsMade);
        Assert.Equal(FirstBilling.AddMonths(2), contract.NextBillingDate);
        Assert.Equal(FirstBilling, contract.BillingAnchor);
        Assert.Equal(FirstBilling.AddMonths(1), contract.LastPaymentOn);
        Assert.Equal(LeasingState.Active, contract.State);
    }

    [Fact]
    public void RecordPayment_AnchoredOn31st_FollowsCalendarMonthsWithoutDrift()
    {
        var contract = NewContract();
        contract.Activate(new DateOnly(2027, 1, 31));

        contract.RecordPayment(new DateOnly(2027, 1, 31));
        var afterFirst = contract.NextBillingDate;
        contract.RecordPayment(new DateOnly(2027, 2, 28));
        var afterSecond = contract.NextBillingDate;

        Assert.Equal(new DateOnly(2027, 2, 28), afterFirst);
        Assert.Equal(new DateOnly(2027, 3, 31), afterSecond);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RecordPayment_OnOrBeforePreviousPaymentDay_Throws_AndChangesNothing(int daysAfterPrevious)
    {
        var contract = NewContract();
        contract.Activate(FirstBilling);
        contract.RecordPayment(FirstBilling);

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.RecordPayment(FirstBilling.AddDays(daysAfterPrevious)));

        Assert.Equal(LeasingState.Active, ex.State);
        Assert.Equal(1, contract.PaymentsMade);
        Assert.Equal(FirstBilling, contract.LastPaymentOn);
        Assert.Equal(FirstBilling.AddMonths(1), contract.NextBillingDate);
    }

    [Fact]
    public void RecordPayment_AfterLastPayment_Throws()
    {
        var contract = NewContract(termMonths: 2);
        contract.Activate(FirstBilling);
        PayAll(contract);

        Assert.True(contract.IsFullyPaid);
        Assert.Null(contract.NextBillingDate);

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.RecordPayment(FirstBilling.AddYears(1)));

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
        contract.RecordPayment(FirstBilling);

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

        var ex = Assert.Throws<InvalidLeasingStateException>(() => contract.RecordPayment(FirstBilling.AddYears(1)));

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
        var before = (contract.State, contract.RejectionReason, contract.PaymentsMade, contract.BillingAnchor, contract.NextBillingDate, contract.LastPaymentOn);
        Action illegal = state switch
        {
            LeasingState.Draft => contract.Close,
            LeasingState.Active => () => contract.Reject("Too late"),
            LeasingState.Rejected => () => contract.Activate(FirstBilling),
            _ => () => contract.RecordPayment(FirstBilling.AddYears(1)),
        };

        Assert.Throws<InvalidLeasingStateException>(illegal);

        Assert.Equal(before, (contract.State, contract.RejectionReason, contract.PaymentsMade, contract.BillingAnchor, contract.NextBillingDate, contract.LastPaymentOn));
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
