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

    public DateTimeOffset? DisbursedAt { get; init; }

    /// <summary>Variable-rate mortgages follow Euribor changes after signing (Observer, ADR-M012).</summary>
    public bool IsSubscribedToEuribor { get; init; }

    /// <summary>When the mortgage became Delinquent (the overdue installment's due date); null otherwise (ADR-M009).</summary>
    public DateOnly? DelinquentSince { get; init; }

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

/// <summary>SCR-08: choose fixed or variable. Can be changed until signing.</summary>
public sealed class RateDecisionRequest
{
    public RateType? RateType { get; init; }
}

/// <summary>The chosen rate with its installment and totals.</summary>
public sealed class RateDecisionResult
{
    public required Guid MortgageId { get; init; }

    public required MortgageState State { get; init; }

    public required RateType RateType { get; init; }

    public required decimal AnnualRate { get; init; }

    public decimal? Euribor { get; init; }

    public decimal? Margin { get; init; }

    public required decimal MonthlyPayment { get; init; }

    public required decimal TotalInterest { get; init; }

    public required decimal TotalCost { get; init; }
}

/// <summary>SCR-09: sign with the authenticator code (SCA, ADR-M013).</summary>
public sealed class SignContractRequest
{
    public string? TotpCode { get; init; }
}

/// <summary>One row of the amortization schedule (SCR-10).</summary>
public sealed class InstallmentView
{
    public required int Seq { get; init; }

    public required DateOnly DueDate { get; init; }

    public required decimal PrincipalPart { get; init; }

    public required decimal InterestPart { get; init; }

    public required decimal Amount { get; init; }

    public required InstallmentStatus Status { get; init; }

    public DateTimeOffset? PaidAt { get; init; }

    public decimal? PaidAmount { get; init; }
}

/// <summary>SCR-10: repay part or all of the principal early (ADR-M021). No fee (ADR-M020).</summary>
public sealed class EarlyRepaymentRequest
{
    /// <summary>EUR, more than 0, at most the remaining principal, whole cents.</summary>
    public decimal? Amount { get; init; }

    public EarlyRepaymentMode? Mode { get; init; }

    /// <summary>The authenticator code (SCA, ADR-M013).</summary>
    public string? TotpCode { get; init; }
}

/// <summary>SCR-10 "preview": both options for an amount, nothing changed.</summary>
public sealed class EarlyRepaymentPreview
{
    public required Guid MortgageId { get; init; }

    public required decimal Amount { get; init; }

    public required decimal RemainingPrincipal { get; init; }

    public required decimal RemainingPrincipalAfter { get; init; }

    public required decimal CurrentMonthlyPayment { get; init; }

    public required int CurrentRemainingTermMonths { get; init; }

    public DateOnly? CurrentLastDueDate { get; init; }

    /// <summary>The amount repays everything: the mortgage closes, whichever mode is chosen.</summary>
    public required bool FullRepayment { get; init; }

    public required EarlyRepaymentOption ReduceTerm { get; init; }

    /// <summary>Null when the remainder is so small that the installment would round to 0.00.</summary>
    public EarlyRepaymentOption? ReducePayment { get; init; }
}

public sealed class EarlyRepaymentOption
{
    public required EarlyRepaymentMode Mode { get; init; }

    public required decimal NewMonthlyPayment { get; init; }

    public required int NewRemainingTermMonths { get; init; }

    public DateOnly? NewLastDueDate { get; init; }

    public required decimal InterestSaved { get; init; }
}

/// <summary>The mortgage after an early repayment.</summary>
public sealed class EarlyRepaymentResult
{
    public required Guid MortgageId { get; init; }

    public required decimal Amount { get; init; }

    public required EarlyRepaymentMode Mode { get; init; }

    public required MortgageState State { get; init; }

    public ClosureReason? ClosureReason { get; init; }

    public required decimal RemainingPrincipal { get; init; }

    public required decimal MonthlyPayment { get; init; }

    public required int RemainingTermMonths { get; init; }

    public DateOnly? NextDueDate { get; init; }

    public DateOnly? LastDueDate { get; init; }

    public required decimal InterestSaved { get; init; }
}
