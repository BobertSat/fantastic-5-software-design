using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Application;

/// <summary>
/// SCR-06 application form (ADR-M007). Nullable fields are required; they're nullable only so a missing value
/// is reported as a validation error and not silently defaulted. The rate is chosen later (SCR-08).
/// </summary>
public sealed class ApplyForMortgageRequest
{
    public decimal PropertyValue { get; init; }

    public decimal DownPayment { get; init; }

    public decimal Amount { get; init; }

    public int TermMonths { get; init; }

    public MortgagePurpose? Purpose { get; init; }

    public decimal NetMonthlyIncome { get; init; }

    public decimal ExistingMonthlyDebt { get; init; }

    /// <summary>Disbursement and repayment account; must be the applicant's own active EUR account.</summary>
    public Guid AccountId { get; init; }

    /// <summary>Reference to the uploaded proof of income (ADR-M015).</summary>
    public string? IncomeProofDocumentRef { get; init; }

    /// <summary>Story 1: explicit consent to the automated credit check. Must be true.</summary>
    public bool CreditCheckConsent { get; init; }
}

/// <summary>One mortgage as shown on SCR-07 to SCR-10.</summary>
public sealed class MortgageDetails
{
    public required Guid Id { get; init; }

    public required MortgageState State { get; init; }

    public ClosureReason? ClosureReason { get; init; }

    public required Guid AccountId { get; init; }

    public required decimal PropertyValue { get; init; }

    public required decimal DownPayment { get; init; }

    public required decimal Amount { get; init; }

    public required int TermMonths { get; init; }

    public required MortgagePurpose Purpose { get; init; }

    public required decimal NetMonthlyIncome { get; init; }

    public required decimal ExistingMonthlyDebt { get; init; }

    public required IReadOnlyList<string> RejectionReasons { get; init; }

    public RateType? RateType { get; init; }

    public decimal? AnnualRate { get; init; }

    public decimal? Margin { get; init; }

    public decimal? MonthlyPayment { get; init; }

    public required decimal RemainingPrincipal { get; init; }

    public required int RemainingTermMonths { get; init; }

    public DateOnly? NextDueDate { get; init; }

    public DateTimeOffset? SignedAt { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>The SCR-07 scoring; null only if scoring never ran.</summary>
    public ScoringResult? Scoring { get; init; }
}

/// <summary>A row of "my mortgages".</summary>
public sealed class MortgageListItem
{
    public required Guid Id { get; init; }

    public required MortgageState State { get; init; }

    public required decimal Amount { get; init; }

    public required int TermMonths { get; init; }

    public RateType? RateType { get; init; }

    public decimal? MonthlyPayment { get; init; }

    public required decimal RemainingPrincipal { get; init; }

    public DateOnly? NextDueDate { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>SCR-07 "Automated risk scoring engine".</summary>
public sealed class ScoringResult
{
    public required bool Approved { get; init; }

    public int? CreditScore { get; init; }

    public decimal? LtvRatio { get; init; }

    public decimal? DtiRatio { get; init; }

    public decimal? StressDtiRatio { get; init; }

    public required IReadOnlyList<ScoringRuleView> Rules { get; init; }

    public required IReadOnlyList<string> RejectionReasons { get; init; }
}

public sealed class ScoringRuleView
{
    public required string Name { get; init; }

    public required decimal Value { get; init; }

    public required decimal Limit { get; init; }

    public required bool Passed { get; init; }

    public required bool Informational { get; init; }
}

/// <summary>One lifecycle change (<c>mortgage_state_transitions</c>).</summary>
public sealed class StateTransitionView
{
    public MortgageState? From { get; init; }

    public required MortgageState To { get; init; }

    public string? Reason { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Actor { get; init; }
}
