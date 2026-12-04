using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using EuroGlobe.Mortgages.Scoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Application;

/// <summary>Applying for a mortgage and reading it back (spec Fig. 1, SCR-06/07; §9.2).</summary>
public interface IMortgageService
{
    /// <summary>
    /// Validates, checks KYC and the account, stores the application in UnderReview, scores it and moves it to
    /// Approved or Rejected in the same request (ADR-M006).
    /// </summary>
    Task<MortgageDetails> ApplyAsync(Guid userId, ApplyForMortgageRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<MortgageListItem>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<MortgageDetails> GetAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken);

    Task<ScoringResult> GetScoringAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StateTransitionView>> GetHistoryAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken);
}

internal sealed class MortgageService(
    MortgagesDbContext db,
    MortgageScorer scorer,
    IMortgageKycGate kyc,
    IAccountService accounts,
    IAuditLog audit,
    IClock clock,
    IOptions<MortgageOptions> options) : IMortgageService
{
    internal const string MortgageCurrency = "EUR";
    internal const string ActiveAccountStatus = "Active";
    internal const string StateChangedAuditAction = "MORTGAGE_STATE_CHANGED";

    public async Task<MortgageDetails> ApplyAsync(Guid userId, ApplyForMortgageRequest request, CancellationToken cancellationToken)
    {
        var data = MortgageApplicationValidator.Validate(request, options.Value);

        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new MortgageRuleViolationException("KYC_NOT_VERIFIED", "Identity verification (KYC) must be completed before applying.");
        }

        await EnsureUsableAccountAsync(userId, data.AccountId, cancellationToken);

        var mortgage = Mortgage.Submit(userId, data, new StateChange(clock.UtcNow, StateChange.UserActor(userId)));
        var outcome = await scorer.ScoreAsync(userId, data, cancellationToken);
        outcome.ApplyTo(mortgage);

        var decided = new StateChange(clock.UtcNow, StateChange.SystemActor, outcome.Approved ? "Automatic scoring passed" : "Automatic scoring failed");
        if (outcome.Approved)
        {
            mortgage.Approve(decided);
        }
        else
        {
            mortgage.Reject(outcome.RejectionReasons, decided);
        }

        db.Mortgages.Add(mortgage);
        await db.SaveChangesAsync(cancellationToken);
        await AuditTransitionsAsync(mortgage, cancellationToken);

        return ToDetails(mortgage);
    }

    public async Task<IReadOnlyList<MortgageListItem>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var mortgages = await db.Mortgages.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        return mortgages.ConvertAll(m => new MortgageListItem
        {
            Id = m.Id,
            State = m.State,
            Amount = m.PrincipalAmount,
            TermMonths = m.TermMonths,
            RateType = m.RateType,
            MonthlyPayment = m.MonthlyPayment,
            RemainingPrincipal = m.RemainingPrincipal,
            NextDueDate = m.NextDueDate,
            CreatedAt = m.CreatedAt,
        });
    }

    public async Task<MortgageDetails> GetAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken) =>
        ToDetails(await FindOwnedAsync(userId, mortgageId, cancellationToken));

    public async Task<ScoringResult> GetScoringAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken) =>
        ToScoring(await FindOwnedAsync(userId, mortgageId, cancellationToken))
        ?? throw new MortgageRuleViolationException("NOT_SCORED", "This application has not been scored.");

    public async Task<IReadOnlyList<StateTransitionView>> GetHistoryAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken)
    {
        await FindOwnedAsync(userId, mortgageId, cancellationToken);

        var transitions = await db.StateTransitions.AsNoTracking()
            .Where(t => t.MortgageId == mortgageId)
            .OrderBy(t => t.Sequence)
            .ToListAsync(cancellationToken);

        return transitions.ConvertAll(t => new StateTransitionView { From = t.FromState, To = t.ToState, Reason = t.Reason, At = t.At, Actor = t.Actor });
    }

    /// <summary>The account must be the applicant's own, active and in euros (spec §9: EUR).</summary>
    private async Task EnsureUsableAccountAsync(Guid userId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = (await accounts.GetAccountsAsync(userId, cancellationToken)).FirstOrDefault(a => a.Id == accountId)
            ?? throw new MortgageAccessDeniedException("The account does not belong to you.");

        if (account.Status != ActiveAccountStatus)
        {
            throw new MortgageRuleViolationException("ACCOUNT_NOT_ACTIVE", $"The account is {account.Status}; an active account is needed.");
        }

        if (account.Currency != MortgageCurrency)
        {
            throw new MortgageRuleViolationException("ACCOUNT_CURRENCY_NOT_SUPPORTED", $"Mortgages are paid in {MortgageCurrency}; the account is in {account.Currency}.");
        }
    }

    /// <summary>404 if it doesn't exist, 403 if it belongs to someone else.</summary>
    private async Task<Mortgage> FindOwnedAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken)
    {
        var mortgage = await db.Mortgages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mortgageId, cancellationToken)
            ?? throw new MortgageNotFoundException(mortgageId);

        return mortgage.UserId == userId
            ? mortgage
            : throw new MortgageAccessDeniedException("This mortgage belongs to another customer.");
    }

    private async Task AuditTransitionsAsync(Mortgage mortgage, CancellationToken cancellationToken)
    {
        foreach (var transition in mortgage.DequeueNewTransitions())
        {
            var details = JsonSerializer.Serialize(new { from = transition.FromState, to = transition.ToState, transition.Reason, transition.Actor });
            await audit.LogAsync(mortgage.UserId, StateChangedAuditAction, "Mortgage", mortgage.Id.ToString(), details, cancellationToken);
        }
    }

    private static MortgageDetails ToDetails(Mortgage m) => new()
    {
        Id = m.Id,
        State = m.State,
        ClosureReason = m.ClosureReason,
        AccountId = m.AccountId,
        PropertyValue = m.PropertyValue,
        DownPayment = m.DownPayment,
        Amount = m.PrincipalAmount,
        TermMonths = m.TermMonths,
        Purpose = m.Purpose,
        NetMonthlyIncome = m.NetMonthlyIncome,
        ExistingMonthlyDebt = m.ExistingMonthlyDebt,
        RejectionReasons = m.RejectionReasons,
        RateType = m.RateType,
        AnnualRate = m.AnnualRate,
        Margin = m.Margin,
        MonthlyPayment = m.MonthlyPayment,
        RemainingPrincipal = m.RemainingPrincipal,
        RemainingTermMonths = m.RemainingTermMonths,
        NextDueDate = m.NextDueDate,
        SignedAt = m.SignedAt,
        ClosedAt = m.ClosedAt,
        CreatedAt = m.CreatedAt,
        UpdatedAt = m.UpdatedAt,
        Scoring = ToScoring(m),
    };

    private static ScoringResult? ToScoring(Mortgage m) => m.ScoringReport is null
        ? null
        : new ScoringResult
        {
            Approved = m.State != MortgageState.Rejected,
            CreditScore = m.CreditScore,
            LtvRatio = m.LtvRatio,
            DtiRatio = m.DtiRatio,
            StressDtiRatio = m.StressDtiRatio,
            Rules = m.ScoringReport.Rules.ConvertAll(r => new ScoringRuleView
            {
                Name = r.Name, Value = r.Value, Limit = r.Limit, Passed = r.Passed, Informational = r.Informational,
            }),
            RejectionReasons = m.RejectionReasons,
        };
}

/// <summary>SCR-06 input rules (ADR-M007, ADR-M015, ADR-M020). Collects every problem, then fails once.</summary>
internal static class MortgageApplicationValidator
{
    internal const int MaxDocumentRefLength = 500;

    public static MortgageApplicationData Validate(ApplyForMortgageRequest r, MortgageOptions limits)
    {
        var errors = new Dictionary<string, string[]>();
        void Error(string field, string message) => errors[field] = [message];

        Money(r.PropertyValue, "propertyValue", mustBePositive: true);
        Money(r.DownPayment, "downPayment", mustBePositive: false);
        Money(r.NetMonthlyIncome, "netMonthlyIncome", mustBePositive: true);
        Money(r.ExistingMonthlyDebt, "existingMonthlyDebt", mustBePositive: false);

        if (r.Amount < limits.MinAmount || r.Amount > limits.MaxAmount)
        {
            Error("amount", $"Must be between {limits.MinAmount:0.##} and {limits.MaxAmount:0.##}.");
        }
        else
        {
            Money(r.Amount, "amount", mustBePositive: true);
        }

        if (!errors.ContainsKey("propertyValue") && !errors.ContainsKey("downPayment") && !errors.ContainsKey("amount")
            && r.Amount + r.DownPayment != r.PropertyValue)
        {
            Error("amount", "Amount plus down payment must equal the property value.");
        }

        if (r.TermMonths < limits.MinTermMonths || r.TermMonths > limits.MaxTermMonths)
        {
            Error("termMonths", $"Must be between {limits.MinTermMonths} and {limits.MaxTermMonths} months.");
        }

        if (r.Purpose is null || !Enum.IsDefined(r.Purpose.Value))
        {
            Error("purpose", "Choose Primary or BuyToLet.");
        }

        if (r.AccountId == Guid.Empty)
        {
            Error("accountId", "Choose the account for disbursement and repayments.");
        }

        if (string.IsNullOrWhiteSpace(r.IncomeProofDocumentRef))
        {
            Error("incomeProofDocumentRef", "Proof of income is required.");
        }
        else if (r.IncomeProofDocumentRef.Length > MaxDocumentRefLength)
        {
            Error("incomeProofDocumentRef", $"Must be at most {MaxDocumentRefLength} characters.");
        }

        if (!r.CreditCheckConsent)
        {
            Error("creditCheckConsent", "Consent to the automated credit check is required.");
        }

        if (errors.Count > 0)
        {
            throw new MortgageValidationException(errors);
        }

        return new MortgageApplicationData(r.AccountId, r.PropertyValue, r.DownPayment, r.Amount, r.TermMonths, r.Purpose!.Value,
            r.NetMonthlyIncome, r.ExistingMonthlyDebt, r.IncomeProofDocumentRef!.Trim(), r.CreditCheckConsent);

        void Money(decimal value, string field, bool mustBePositive)
        {
            if (mustBePositive ? value <= 0 : value < 0)
            {
                Error(field, mustBePositive ? "Must be greater than 0." : "Must not be negative.");
            }
            else if (value != AmortizationCalculator.RoundMoney(value))
            {
                Error(field, "Must have at most 2 decimal places.");
            }
        }
    }
}
