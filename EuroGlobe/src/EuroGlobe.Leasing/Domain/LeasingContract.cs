using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Domain;

/// <summary>
/// A customer's lease of one vehicle. The state only changes through the guarded methods below;
/// an illegal transition throws <see cref="InvalidLeasingStateException"/> and changes nothing (ADR-L001).
/// </summary>
internal sealed class LeasingContract
{
    internal LeasingContract(
        Guid userId,
        Guid accountId,
        Guid vehicleId,
        int termMonths,
        int annualKm,
        decimal vehiclePrice,
        decimal downPayment,
        decimal residualValue,
        BaseInsuranceType baseInsurance,
        bool hasExtendedWarranty,
        bool hasTravelCoverage,
        decimal insuranceMonthlyPrice,
        decimal monthlyFee,
        DateTimeOffset createdAt)
    {
        RequireId(userId, nameof(userId));
        RequireId(accountId, nameof(accountId));
        RequireId(vehicleId, nameof(vehicleId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(termMonths);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(annualKm);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(vehiclePrice);
        ArgumentOutOfRangeException.ThrowIfNegative(downPayment);
        ArgumentOutOfRangeException.ThrowIfNegative(residualValue);
        if (downPayment + residualValue > vehiclePrice)
        {
            // Otherwise the customer would pay more than the car loses in value (ADR-L002).
            throw new ArgumentOutOfRangeException(nameof(downPayment), downPayment, "Down payment plus residual value exceeds the vehicle price.");
        }

        if (!Enum.IsDefined(baseInsurance))
        {
            throw new ArgumentOutOfRangeException(nameof(baseInsurance), baseInsurance, "Unknown base insurance.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(insuranceMonthlyPrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(monthlyFee);

        UserId = userId;
        AccountId = accountId;
        VehicleId = vehicleId;
        TermMonths = termMonths;
        AnnualKm = annualKm;
        VehiclePrice = vehiclePrice;
        DownPayment = downPayment;
        ResidualValue = residualValue;
        BaseInsurance = baseInsurance;
        HasExtendedWarranty = hasExtendedWarranty;
        HasTravelCoverage = hasTravelCoverage;
        InsuranceMonthlyPrice = insuranceMonthlyPrice;
        MonthlyFee = monthlyFee;
        CreatedAt = createdAt;
    }

    // For EF Core only.
    private LeasingContract()
    {
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid UserId { get; private set; }

    // The accounts module owns the account, so there is no foreign key (ADR-M001).
    public Guid AccountId { get; private set; }

    public Guid VehicleId { get; private set; }

    public int TermMonths { get; private set; }

    public int AnnualKm { get; private set; }

    // A snapshot: a later catalog price change must not change a signed contract.
    public decimal VehiclePrice { get; private set; }

    public decimal DownPayment { get; private set; }

    public decimal ResidualValue { get; private set; }

    public BaseInsuranceType BaseInsurance { get; private set; }

    public bool HasExtendedWarranty { get; private set; }

    public bool HasTravelCoverage { get; private set; }

    public decimal InsuranceMonthlyPrice { get; private set; }

    public decimal MonthlyFee { get; private set; }

    public LeasingState State { get; private set; } = LeasingState.Draft;

    public string? RejectionReason { get; private set; }

    // Every billing date is computed from this first one, so a lease starting on the 31st bills on the
    // last day of short months and goes back to the 31st afterwards.
    public DateOnly? BillingAnchor { get; private set; }

    // Null before activation and once every payment has been made.
    public DateOnly? NextBillingDate { get; private set; }

    // Lets the billing job take at most one payment per contract per day (ADR-L005).
    public DateOnly? LastPaymentOn { get; private set; }

    public int PaymentsMade { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsFullyPaid => PaymentsMade == TermMonths;

    public void Activate(DateOnly firstBillingDate)
    {
        EnsureState(LeasingState.Draft, "activate");

        State = LeasingState.Active;
        BillingAnchor = firstBillingDate;
        NextBillingDate = firstBillingDate;
    }

    public void Reject(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        EnsureState(LeasingState.Draft, "reject");

        State = LeasingState.Rejected;
        RejectionReason = reason;
    }

    public void RecordPayment(DateOnly paidOn)
    {
        EnsureState(LeasingState.Active, "record a payment");
        if (IsFullyPaid)
        {
            throw new InvalidLeasingStateException(State, "record a payment after the last one");
        }

        if (LastPaymentOn is { } last && paidOn <= last)
        {
            throw new InvalidLeasingStateException(State, "record a payment on or before the day of the previous one");
        }

        PaymentsMade++;
        LastPaymentOn = paidOn;
        NextBillingDate = IsFullyPaid ? null : BillingAnchor!.Value.AddMonths(PaymentsMade);
    }

    public void Close()
    {
        EnsureState(LeasingState.Active, "close");
        if (!IsFullyPaid)
        {
            throw new InvalidLeasingStateException(State, "close before the last payment");
        }

        State = LeasingState.Closed;
    }

    private void EnsureState(LeasingState required, string action)
    {
        if (State != required)
        {
            throw new InvalidLeasingStateException(State, action);
        }
    }

    private static void RequireId(Guid id, string name)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An id is required.", name);
        }
    }
}
