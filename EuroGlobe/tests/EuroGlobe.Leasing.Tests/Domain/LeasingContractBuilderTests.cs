using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests.Domain;

public sealed class LeasingContractBuilderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 30, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();

    private static readonly Vehicle Audi = new()
    {
        Model = "Audi Q4 45 e-tron",
        Vin = "WAUZZZF40RA000001",
        Price = 56_200m,
        Stock = 3,
        DealerName = "Audi Vilnius",
    };

    private static LeasingContractBuilder NewBuilder()
    {
        var options = LeasingTestContext.DefaultOptions();
        return new LeasingContractBuilder(options, new PaymentCalculator(options), new FakeClock(Now));
    }

    // The spec example, fully configured.
    private static LeasingContractBuilder SpecExample() => NewBuilder()
        .SetCar(Audi)
        .SetDurationMonths(36)
        .SetAnnualMileageLimit(20_000)
        .SetInsuranceOption(BaseInsuranceType.FullKasko)
        .SetDownPayment(5_620m)
        .SetCustomer(User, Account);

    private static IReadOnlyDictionary<string, string[]> ErrorsOf(LeasingContractBuilder builder) =>
        Assert.Throws<LeasingValidationException>(builder.Build).Errors;

    [Fact]
    public void ValidBuild_ReturnsDraftContractWithAllFieldsSet()
    {
        var contract = SpecExample().Build();

        Assert.Equal(LeasingState.Draft, contract.State);
        Assert.Equal((User, Account, Audi.Id), (contract.UserId, contract.AccountId, contract.VehicleId));
        Assert.Equal((36, 20_000), (contract.TermMonths, contract.AnnualKm));
        Assert.Equal((56_200m, 5_620m, 39_340m), (contract.VehiclePrice, contract.DownPayment, contract.ResidualValue));
        Assert.Equal((BaseInsuranceType.FullKasko, false, false, 60m),
            (contract.BaseInsurance, contract.HasExtendedWarranty, contract.HasTravelCoverage, contract.InsuranceMonthlyPrice));
        Assert.Equal(428.42m, contract.MonthlyFee);
        Assert.Equal(Now, contract.CreatedAt);
        Assert.Equal(0, contract.PaymentsMade);
        Assert.Null(contract.NextBillingDate);
    }

    [Fact]
    public void AddOns_SetFlagsAndAddTheirPriceToTheFee()
    {
        var plain = SpecExample().Build();

        var contract = SpecExample()
            .SetInsuranceOption(BaseInsuranceType.Franchise, InsuranceAddOn.ExtendedWarranty, InsuranceAddOn.TravelCoverage)
            .Build();

        Assert.Equal(BaseInsuranceType.Franchise, contract.BaseInsurance);
        Assert.True(contract.HasExtendedWarranty);
        Assert.True(contract.HasTravelCoverage);
        Assert.Equal(63m, contract.InsuranceMonthlyPrice);
        Assert.Equal(plain.MonthlyFee + 3m, contract.MonthlyFee);
    }

    [Fact]
    public void DuplicateAddOn_IsCountedOnce()
    {
        var contract = SpecExample()
            .SetInsuranceOption(BaseInsuranceType.FullKasko, InsuranceAddOn.TravelCoverage, InsuranceAddOn.TravelCoverage)
            .Build();

        Assert.Equal(68m, contract.InsuranceMonthlyPrice);
    }

    [Fact]
    public void DownPaymentNotSet_DefaultsToZero()
    {
        var contract = NewBuilder()
            .SetCar(Audi).SetDurationMonths(36).SetAnnualMileageLimit(20_000)
            .SetInsuranceOption(BaseInsuranceType.FullKasko).SetCustomer(User, Account)
            .Build();

        Assert.Equal(0m, contract.DownPayment);
    }

    [Fact]
    public void DownPayment_UpToPriceMinusResidual_IsAccepted()
    {
        var contract = SpecExample().SetDownPayment(16_860m).Build();

        Assert.Equal(16_860m, contract.DownPayment);
    }

    // Keyed by case name: xunit theory data must be public, and the builder is internal.
    private static readonly Dictionary<string, (string Field, Func<LeasingContractBuilder, LeasingContractBuilder> Break)> InvalidCases = new()
    {
        ["term not allowed"] = ("termMonths", b => b.SetDurationMonths(12)),
        ["km not allowed"] = ("annualKm", b => b.SetAnnualMileageLimit(25_000)),
        ["negative down payment"] = ("downPayment", b => b.SetDownPayment(-1m)),
        ["down payment above price minus residual"] = ("downPayment", b => b.SetDownPayment(16_860.01m)),
        ["down payment with fractions of a cent"] = ("downPayment", b => b.SetDownPayment(100.005m)),
        ["no base insurance"] = ("insurance", b => b.SetInsuranceOption(null)),
        ["unknown base insurance"] = ("insurance", b => b.SetInsuranceOption((BaseInsuranceType)99)),
        ["unknown add-on"] = ("insurance", b => b.SetInsuranceOption(BaseInsuranceType.FullKasko, (InsuranceAddOn)99)),
        ["empty user"] = ("customer", b => b.SetCustomer(Guid.Empty, Account)),
        ["empty account"] = ("customer", b => b.SetCustomer(User, Guid.Empty)),
    };

    public static TheoryData<string> InvalidCaseNames => new(InvalidCases.Keys);

    [Theory]
    [MemberData(nameof(InvalidCaseNames))]
    public void InvalidInput_IsReportedUnderItsField(string caseName)
    {
        var (field, breakIt) = InvalidCases[caseName];

        var errors = ErrorsOf(breakIt(SpecExample()));

        Assert.Equal(new[] { field }, errors.Keys);
        Assert.NotEmpty(errors[field]);
    }

    [Fact]
    public void NothingSet_ReportsEveryRequiredSetting()
    {
        var errors = ErrorsOf(NewBuilder());

        Assert.Equal(new[] { "annualKm", "customer", "insurance", "termMonths", "vehicleId" }, errors.Keys.Order());
    }

    [Fact]
    public void SeveralInvalidInputs_AreAllReported()
    {
        var errors = ErrorsOf(SpecExample().SetDurationMonths(60).SetAnnualMileageLimit(1).SetInsuranceOption(null).SetDownPayment(-5m));

        Assert.Equal(new[] { "annualKm", "downPayment", "insurance", "termMonths" }, errors.Keys.Order());
    }

    [Fact]
    public void DownPaymentAbovePrice_WithInvalidTerm_IsStillReported()
    {
        var errors = ErrorsOf(SpecExample().SetDurationMonths(12).SetDownPayment(60_000m));

        Assert.Contains("vehicle price", Assert.Single(errors["downPayment"]));
    }

    [Fact]
    public void ValidationException_HasCodeAndClearMessages()
    {
        var ex = Assert.Throws<LeasingValidationException>(SpecExample().SetDurationMonths(12).Build);

        Assert.Equal("LEASING_VALIDATION", ex.Code);
        Assert.Equal("Must be one of 24, 36, 48 months.", Assert.Single(ex.Errors["termMonths"]));
    }
}
