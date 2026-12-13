using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Application;

/// <summary>SCR-10 early repayment: reduce the term or the installment (ADR-M021).</summary>
public interface IMortgageEarlyRepaymentService
{
    /// <summary>Both options for <paramref name="amount"/>; nothing is changed and no code is needed.</summary>
    Task<EarlyRepaymentPreview> PreviewAsync(Guid userId, Guid mortgageId, decimal? amount, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies the TOTP code (ADR-M013), debits the account and rebuilds the future schedule, all or nothing
    /// (ADR-M016). Repaying everything closes the mortgage (Closed, Repaid).
    /// </summary>
    Task<EarlyRepaymentResult> RepayAsync(Guid userId, Guid mortgageId, EarlyRepaymentRequest request, CancellationToken cancellationToken);
}

internal sealed class MortgageEarlyRepaymentService(
    MortgageAccess access,
    MortgageAudit audit,
    MortgageMoneyMovement money,
    IScaService sca,
    IAccountService accounts,
    IClock clock) : IMortgageEarlyRepaymentService
{
    public async Task<EarlyRepaymentPreview> PreviewAsync(Guid userId, Guid mortgageId, decimal? amount, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var value = ValidateAmount(amount, errors);
        ThrowIfAny(errors);

        var mortgage = await access.FindOwnedAsync(userId, mortgageId, forUpdate: false, withInstallments: true, cancellationToken);
        var future = mortgage.FutureForEarlyRepayment(value, Today());
        var reduceTerm = EarlyRepaymentCalculator.Plan(future, value, EarlyRepaymentMode.ReduceTerm)!;
        var reducePayment = EarlyRepaymentCalculator.Plan(future, value, EarlyRepaymentMode.ReducePayment);

        return new EarlyRepaymentPreview
        {
            MortgageId = mortgage.Id,
            Amount = value,
            RemainingPrincipal = mortgage.RemainingPrincipal,
            RemainingPrincipalAfter = mortgage.RemainingPrincipal - value,
            CurrentMonthlyPayment = future.Payment,
            CurrentRemainingTermMonths = future.Count,
            CurrentLastDueDate = future.FirstDueDate.AddMonths(future.Count - 1),
            FullRepayment = value == mortgage.RemainingPrincipal,
            ReduceTerm = ToOption(reduceTerm),
            ReducePayment = reducePayment is null ? null : ToOption(reducePayment),
        };
    }

    public async Task<EarlyRepaymentResult> RepayAsync(Guid userId, Guid mortgageId, EarlyRepaymentRequest request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var amount = ValidateAmount(request.Amount, errors);
        if (request.Mode is not { } mode || !Enum.IsDefined(mode))
        {
            errors["mode"] = ["Choose ReduceTerm or ReducePayment."];
            mode = default;
        }

        if (string.IsNullOrWhiteSpace(request.TotpCode))
        {
            errors["totpCode"] = ["Enter the code from your authenticator app."];
        }

        ThrowIfAny(errors);

        var mortgage = await access.FindOwnedAsync(userId, mortgageId, forUpdate: true, withInstallments: true, cancellationToken);
        var now = clock.UtcNow;

        // State and amount rules first (409/422), so a customer isn't asked for a code that can't be used.
        var future = mortgage.FutureForEarlyRepayment(amount, DateOnly.FromDateTime(now.UtcDateTime));
        var plan = EarlyRepaymentCalculator.Plan(future, amount, mode)
            ?? throw new MortgageRuleViolationException("REMAINDER_TOO_SMALL",
                "What would be left is too small to spread over the remaining months. Repay everything, or reduce the term.");

        if (!await sca.VerifyTotpAsync(userId, request.TotpCode!, cancellationToken))
        {
            throw new MortgageRuleViolationException("SCA_FAILED", "The authenticator code is not valid.");
        }

        if (await accounts.GetAvailableBalanceAsync(mortgage.AccountId, cancellationToken) < amount)
        {
            throw new MortgageRuleViolationException(AccountOperationException.InsufficientFunds,
                FormattableString.Invariant($"The account doesn't have {amount:0.00} EUR available."));
        }

        var record = mortgage.ApplyEarlyRepayment(amount, plan,
            new StateChange(now, StateChange.UserActor(userId), FormattableString.Invariant($"Repaid early ({amount:0.00} EUR)")));
        try
        {
            await money.RunAsync(mortgage,
                move: () => accounts.DebitAsync(mortgage.AccountId, amount, $"Mortgage {mortgage.Id} early repayment", CancellationToken.None),
                reverse: () => accounts.CreditAsync(mortgage.AccountId, amount, $"Reversal of mortgage {mortgage.Id} early repayment", CancellationToken.None),
                amount,
                cancellationToken);
        }
        catch (AccountOperationException ex)
        {
            throw new MortgageRuleViolationException(ex.Code, $"The repayment was refused: {ex.Message}");
        }

        await audit.TransitionsAsync(mortgage, cancellationToken);
        await audit.EventAsync(mortgage, MortgageAudit.EarlyRepaid,
            new { amount, mode, record.OldPayment, record.NewPayment, record.OldTermMonths, record.NewTermMonths, record.InterestSaved },
            cancellationToken);

        return new EarlyRepaymentResult
        {
            MortgageId = mortgage.Id,
            Amount = amount,
            Mode = mode,
            State = mortgage.State,
            ClosureReason = mortgage.ClosureReason,
            RemainingPrincipal = mortgage.RemainingPrincipal,
            MonthlyPayment = plan.NewPayment,
            RemainingTermMonths = mortgage.RemainingTermMonths,
            NextDueDate = mortgage.NextDueDate,
            LastDueDate = plan.LastDueDate,
            InterestSaved = plan.InterestSaved,
        };
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    private static decimal ValidateAmount(decimal? amount, Dictionary<string, string[]> errors)
    {
        if (amount is not { } value || value <= 0)
        {
            errors["amount"] = ["Enter an amount greater than 0."];
            return 0m;
        }

        if (decimal.Round(value, 2) != value)
        {
            errors["amount"] = ["Use whole cents (at most 2 decimals)."];
        }

        return value;
    }

    private static void ThrowIfAny(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
        {
            throw new MortgageValidationException(errors);
        }
    }

    private static EarlyRepaymentOption ToOption(EarlyRepaymentPlan plan) => new()
    {
        Mode = plan.Mode,
        NewMonthlyPayment = plan.NewPayment,
        NewRemainingTermMonths = plan.NewTermMonths,
        NewLastDueDate = plan.LastDueDate,
        InterestSaved = plan.InterestSaved,
    };
}
