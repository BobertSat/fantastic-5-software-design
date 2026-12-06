using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Euribor;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Mortgages.Application;

/// <summary>From approval to an active loan: choose the rate (SCR-08), sign and disburse (SCR-09), see the schedule (SCR-10).</summary>
public interface IMortgageContractService
{
    /// <summary>Approved only; choosing again replaces the earlier choice (ADR-M006).</summary>
    Task<RateDecisionResult> DecideRateAsync(Guid userId, Guid mortgageId, RateDecisionRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies the TOTP code, activates the mortgage, stores the schedule and credits the principal to the
    /// customer's account, all or nothing (ADR-M013, ADR-M016).
    /// </summary>
    Task<MortgageDetails> SignAsync(Guid userId, Guid mortgageId, SignContractRequest request, CancellationToken cancellationToken);

    /// <summary>The amortization schedule; empty until the contract is signed.</summary>
    Task<IReadOnlyList<InstallmentView>> GetScheduleAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken);
}

internal sealed class MortgageContractService(
    MortgagesDbContext db,
    MortgageAccess access,
    MortgageAudit audit,
    InterestStrategyFactory strategies,
    IScaService sca,
    IAccountService accounts,
    IEuriborPublisher euriborPublisher,
    IClock clock,
    ILogger<MortgageContractService> logger) : IMortgageContractService
{
    public async Task<RateDecisionResult> DecideRateAsync(Guid userId, Guid mortgageId, RateDecisionRequest request, CancellationToken cancellationToken)
    {
        if (request.RateType is not { } rateType || !Enum.IsDefined(rateType))
        {
            throw new MortgageValidationException(new Dictionary<string, string[]> { ["rateType"] = ["Choose Fixed or Variable."] });
        }

        var mortgage = await access.FindOwnedAsync(userId, mortgageId, forUpdate: true, withInstallments: false, cancellationToken);
        var strategy = await strategies.CreateAsync(rateType, cancellationToken);
        var variable = strategy as VariableRateStrategy;
        var payment = strategy.CalculateMonthlyPayment(mortgage.PrincipalAmount, mortgage.TermMonths);

        mortgage.SelectRate(new RateSelection(rateType, strategy.GetAnnualRate(), variable?.Margin, payment), clock.UtcNow);
        await db.SaveOrConflictAsync(cancellationToken);

        var totalInterest = strategy.CalculateInterest(mortgage.PrincipalAmount, mortgage.TermMonths);
        await audit.EventAsync(mortgage, MortgageAudit.RateSelected,
            new { rateType, annualRate = strategy.GetAnnualRate(), monthlyPayment = payment }, cancellationToken);

        return new RateDecisionResult
        {
            MortgageId = mortgage.Id,
            State = mortgage.State,
            RateType = rateType,
            AnnualRate = strategy.GetAnnualRate(),
            Euribor = variable?.Euribor,
            Margin = variable?.Margin,
            MonthlyPayment = payment,
            TotalInterest = totalInterest,
            TotalCost = mortgage.PrincipalAmount + totalInterest,
        };
    }

    public async Task<MortgageDetails> SignAsync(Guid userId, Guid mortgageId, SignContractRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.TotpCode))
        {
            throw new MortgageValidationException(new Dictionary<string, string[]> { ["totpCode"] = ["Enter the code from your authenticator app."] });
        }

        var mortgage = await access.FindOwnedAsync(userId, mortgageId, forUpdate: true, withInstallments: false, cancellationToken);
        var now = clock.UtcNow;

        // A variable contract is signed at today's Euribor: the Observer only follows changes after signing (ADR-M011).
        if (mortgage is { State: MortgageState.Approved, RateType: RateType.Variable })
        {
            var current = (VariableRateStrategy)await strategies.CreateAsync(RateType.Variable, cancellationToken);
            mortgage.SelectRate(new RateSelection(RateType.Variable, current.GetAnnualRate(), current.Margin,
                current.CalculateMonthlyPayment(mortgage.PrincipalAmount, mortgage.TermMonths)), now);
        }

        // State rules first (409), so a customer isn't asked for a code that can't be used.
        mortgage.Sign(new StateChange(now, StateChange.UserActor(userId), "Contract signed"));

        if (!await sca.VerifyTotpAsync(userId, request.TotpCode, cancellationToken))
        {
            throw new MortgageRuleViolationException("SCA_FAILED", "The authenticator code is not valid.");
        }

        var schedule = AmortizationCalculator.Schedule(mortgage.PrincipalAmount, mortgage.AnnualRate!.Value, mortgage.TermMonths,
            RepaymentCalendar.FirstDueDate(DateOnly.FromDateTime(now.UtcDateTime)));
        mortgage.StartRepayment(schedule, now);
        if (mortgage.RateType == RateType.Variable)
        {
            euriborPublisher.Subscribe(mortgage); // Observer: follows Euribor from now on (ADR-M012)
        }

        await DisburseAsync(mortgage, cancellationToken);

        await audit.TransitionsAsync(mortgage, cancellationToken);
        await audit.EventAsync(mortgage, MortgageAudit.Disbursed,
            new { amount = mortgage.PrincipalAmount, accountId = mortgage.AccountId }, cancellationToken);
        return MortgageService.ToDetails(mortgage);
    }

    public async Task<IReadOnlyList<InstallmentView>> GetScheduleAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken)
    {
        await access.FindOwnedAsync(userId, mortgageId, forUpdate: false, withInstallments: false, cancellationToken);

        var installments = await db.Installments.AsNoTracking()
            .Where(i => i.MortgageId == mortgageId)
            .OrderBy(i => i.Seq)
            .ToListAsync(cancellationToken);

        return installments.ConvertAll(ToView);
    }

    internal static InstallmentView ToView(Installment i) => new()
    {
        Seq = i.Seq,
        DueDate = i.DueDate,
        PrincipalPart = i.PrincipalPart,
        InterestPart = i.InterestPart,
        Amount = i.Amount,
        Status = i.Status,
        PaidAt = i.PaidAt,
        PaidAmount = i.PaidAmount,
    };

    /// <summary>
    /// ADR-M016: save inside a transaction, move the money, then commit. A failed credit rolls everything back
    /// (422 with the account module's code); a failed commit after a successful credit is compensated with a debit.
    /// Money calls ignore request cancellation so they can't stop halfway.
    /// </summary>
    private async Task DisburseAsync(Mortgage mortgage, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveOrConflictAsync(cancellationToken);

        try
        {
            await accounts.CreditAsync(mortgage.AccountId, mortgage.PrincipalAmount, $"Mortgage disbursement {mortgage.Id}", CancellationToken.None);
        }
        catch (AccountOperationException ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw new MortgageRuleViolationException(ex.Code, $"The loan could not be paid into the account: {ex.Message}");
        }

        try
        {
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception commitError)
        {
            await CompensateAsync(mortgage, commitError);
            throw;
        }
    }

    private async Task CompensateAsync(Mortgage mortgage, Exception commitError)
    {
        logger.LogError(commitError, "Commit failed after disbursing mortgage {MortgageId}; reversing the credit", mortgage.Id);
        try
        {
            await accounts.DebitAsync(mortgage.AccountId, mortgage.PrincipalAmount, $"Reversal of mortgage disbursement {mortgage.Id}", CancellationToken.None);
            await audit.EventAsync(mortgage, MortgageAudit.Compensation,
                new { reversed = mortgage.PrincipalAmount, accountId = mortgage.AccountId, reason = commitError.GetType().Name }, CancellationToken.None);
        }
        catch (Exception compensationError)
        {
            // Money is out but the mortgage isn't stored: needs a person. Audited so it can be found.
            logger.LogCritical(compensationError, "Reversing the disbursement of mortgage {MortgageId} failed", mortgage.Id);
            await audit.EventAsync(mortgage, MortgageAudit.CompensationFailed,
                new { amount = mortgage.PrincipalAmount, accountId = mortgage.AccountId, error = compensationError.Message }, CancellationToken.None);
        }
    }
}
