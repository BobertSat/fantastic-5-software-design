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
        decimal downPayment,
        decimal monthlyFee,
        DateTimeOffset createdAt)
    {
        RequireId(userId, nameof(userId));
        RequireId(accountId, nameof(accountId));
        RequireId(vehicleId, nameof(vehicleId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(termMonths);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(annualKm);
        ArgumentOutOfRangeException.ThrowIfNegative(downPayment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(monthlyFee);

        UserId = userId;
        AccountId = accountId;
        VehicleId = vehicleId;
        TermMonths = termMonths;
        AnnualKm = annualKm;
        DownPayment = downPayment;
        MonthlyFee = monthlyFee;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid UserId { get; private set; }

    /// <summary>The account the fees are debited from (accounts module; no foreign key, ADR-M001).</summary>
    public Guid AccountId { get; private set; }

    public Guid VehicleId { get; private set; }

    public int TermMonths { get; private set; }

    public int AnnualKm { get; private set; }

    public decimal DownPayment { get; private set; }

    public decimal MonthlyFee { get; private set; }

    public LeasingState State { get; private set; } = LeasingState.Draft;

    public string? RejectionReason { get; private set; }

    /// <summary>
    /// The first billing date. Every later date is computed from it, so a lease starting on the 31st
    /// bills on the last day of short months and goes back to the 31st afterwards.
    /// </summary>
    public DateOnly? BillingAnchor { get; private set; }

    /// <summary>Null before activation and once every payment has been made.</summary>
    public DateOnly? NextBillingDate { get; private set; }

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

    public void RecordPayment()
    {
        EnsureState(LeasingState.Active, "record a payment");
        if (IsFullyPaid)
        {
            throw new InvalidLeasingStateException(State, "record a payment after the last one");
        }

        PaymentsMade++;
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
