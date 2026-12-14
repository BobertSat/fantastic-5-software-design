using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Application;

/// <summary>Repayments a customer or an admin starts (ADR-M009, ADR-M010).</summary>
public interface IMortgageRepaymentService
{
    /// <summary>
    /// Pays every installment due so far (overdue first, oldest first) in one go, without a TOTP code
    /// (ADR-M013). Not enough money: 422 <c>INSUFFICIENT_FUNDS</c> and nothing is paid.
    /// </summary>
    Task<PaymentResult> PayDueAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken);

    /// <summary>Admin/demo: ends a Delinquent mortgage (Closed, Terminated).</summary>
    Task<MortgageDetails> TerminateAsync(Guid mortgageId, CancellationToken cancellationToken);
}

public sealed class PaymentResult
{
    public required int InstallmentsPaid { get; init; }

    public required decimal AmountPaid { get; init; }

    public required MortgageState State { get; init; }

    public ClosureReason? ClosureReason { get; init; }

    public required decimal RemainingPrincipal { get; init; }

    public DateOnly? NextDueDate { get; init; }
}

/// <summary>What the daily job did for one mortgage.</summary>
internal enum RepaymentOutcome
{
    NothingDue,
    Paid,
    Missed,
    PartlyPaid,
}

/// <summary>
/// The lifecycle rules after a repayment attempt (ADR-M009, ADR-M010), in this order:
/// 1. Delinquent with nothing overdue: back to Active.
/// 2. Active with an installment overdue for at least the grace days: Delinquent since its due date + grace.
/// 3. Delinquent for more than the termination limit: Closed (Terminated).
/// 4. Active with nothing left to repay: Closed (Repaid).
/// </summary>
internal static class RepaymentLifecycle
{
    public static void Apply(Mortgage mortgage, DateOnly today, DateTimeOffset now, MortgageOptions options, string actor)
    {
        if (mortgage.State == MortgageState.Delinquent && !mortgage.HasOverdueInstallments)
        {
            mortgage.Regularize(new StateChange(now, actor, "All overdue installments paid"));
        }

        if (mortgage.State == MortgageState.Active)
        {
            var late = mortgage.Installments
                .Where(i => i.Status == InstallmentStatus.Overdue && today.DayNumber - i.DueDate.DayNumber >= options.DelinquencyGraceDays)
                .OrderBy(i => i.Seq)
                .FirstOrDefault();
            if (late is not null)
            {
                mortgage.MarkOverdue(late.DueDate.AddDays(options.DelinquencyGraceDays),
                    new StateChange(now, actor, $"Installment {late.Seq} due {late.DueDate:yyyy-MM-dd} not paid"));
            }
        }

        if (mortgage is { State: MortgageState.Delinquent, DelinquentSince: { } since }
            && today.DayNumber - since.DayNumber > options.TerminationAfterDelinquentDays)
        {
            mortgage.Terminate(new StateChange(now, actor, $"Delinquent for more than {options.TerminationAfterDelinquentDays} days"));
        }

        if (mortgage is { State: MortgageState.Active, RemainingPrincipal: 0m })
        {
            mortgage.CloseRepaid(new StateChange(now, actor, "Fully repaid"));
        }
    }
}

/// <summary>
/// The daily job's work for one mortgage (ADR-M009): collect what is due as of today, oldest first, as far as
/// the available balance goes; the rest becomes overdue. Idempotent: paid installments are never collected
/// again, and a run that changes nothing writes nothing.
/// </summary>
internal sealed class MortgageRepaymentProcessor(
    MortgagesDbContext db,
    IAccountService accounts,
    MortgageMoneyMovement money,
    MortgageAudit audit,
    IOptions<MortgageOptions> options)
{
    public async Task<RepaymentOutcome> ProcessAsync(Guid mortgageId, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mortgage = await LoadAsync(mortgageId, cancellationToken);
        var due = mortgage.UnpaidDueOn(today);
        var affordable = due.Count == 0 ? [] : await AffordablePrefixAsync(mortgage, due, cancellationToken);

        if (affordable.Count > 0)
        {
            try
            {
                await CollectAsync(mortgage, affordable, due, today, now, StateChange.SystemActor, cancellationToken);
                await audit.TransitionsAsync(mortgage, cancellationToken);
                return affordable.Count == due.Count ? RepaymentOutcome.Paid : RepaymentOutcome.PartlyPaid;
            }
            catch (AccountOperationException)
            {
                // The account refused after all (e.g. blocked meanwhile): start over and treat everything due as missed.
                db.ChangeTracker.Clear();
                mortgage = await LoadAsync(mortgageId, cancellationToken);
                due = mortgage.UnpaidDueOn(today);
            }
        }

        mortgage.RecordMissed(due, now);
        RepaymentLifecycle.Apply(mortgage, today, now, options.Value, StateChange.SystemActor);
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveOrConflictAsync(cancellationToken);
            await audit.TransitionsAsync(mortgage, cancellationToken);
        }

        return due.Count == 0 ? RepaymentOutcome.NothingDue : RepaymentOutcome.Missed;
    }

    /// <summary>Marks <paramref name="paid"/> paid (the rest of <paramref name="due"/> missed), applies the lifecycle and debits.</summary>
    internal async Task CollectAsync(Mortgage mortgage, IReadOnlyList<Installment> paid, IReadOnlyList<Installment> due,
        DateOnly today, DateTimeOffset now, string actor, CancellationToken cancellationToken)
    {
        mortgage.RecordPaid(paid, now);
        mortgage.RecordMissed(due.Except(paid).ToList(), now);
        RepaymentLifecycle.Apply(mortgage, today, now, options.Value, actor);

        var total = paid.Sum(i => i.Amount);
        IReadOnlyList<LedgerLine> lines = paid
            .Select(i => new LedgerLine(i.Amount, LedgerEntryType.Withdrawal, $"Mortgage {mortgage.Id} installment {i.Seq} due {i.DueDate:yyyy-MM-dd}"))
            .ToList();
        await money.RunAsync(mortgage,
            move: () => accounts.DebitAsync(mortgage.AccountId, lines, null, CancellationToken.None),
            reverse: () => accounts.CreditAsync(mortgage.AccountId, total, $"Reversal of mortgage {mortgage.Id} installments", CancellationToken.None),
            total,
            cancellationToken);
        await audit.EventAsync(mortgage, MortgageAudit.InstallmentsPaid,
            new { installments = paid.Select(i => i.Seq).ToList(), amount = total, by = actor }, cancellationToken);
    }

    private async Task<Mortgage> LoadAsync(Guid mortgageId, CancellationToken cancellationToken) =>
        await db.Mortgages.Include(m => m.Installments).SingleAsync(m => m.Id == mortgageId, cancellationToken);

    /// <summary>The oldest installments whose total fits in the available balance.</summary>
    private async Task<IReadOnlyList<Installment>> AffordablePrefixAsync(Mortgage mortgage, IReadOnlyList<Installment> due, CancellationToken cancellationToken)
    {
        decimal available;
        try
        {
            available = await accounts.GetAvailableBalanceAsync(mortgage.AccountId, cancellationToken);
        }
        catch (AccountOperationException)
        {
            available = 0m;
        }

        var affordable = new List<Installment>();
        var total = 0m;
        foreach (var installment in due)
        {
            if (total + installment.Amount > available)
            {
                break;
            }

            total += installment.Amount;
            affordable.Add(installment);
        }

        return affordable;
    }
}

internal sealed class MortgageRepaymentService(
    MortgagesDbContext db,
    MortgageAccess access,
    MortgageAudit audit,
    MortgageRepaymentProcessor processor,
    IAccountService accounts,
    IClock clock) : IMortgageRepaymentService
{
    public async Task<PaymentResult> PayDueAsync(Guid userId, Guid mortgageId, CancellationToken cancellationToken)
    {
        var mortgage = await access.FindOwnedAsync(userId, mortgageId, forUpdate: true, withInstallments: true, cancellationToken);
        mortgage.EnsureCanPayInstallments();

        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var due = mortgage.UnpaidDueOn(today);
        if (due.Count == 0)
        {
            throw new MortgageRuleViolationException("NOTHING_DUE", "No installment is due yet.");
        }

        var total = due.Sum(i => i.Amount);
        if (await accounts.GetAvailableBalanceAsync(mortgage.AccountId, cancellationToken) < total)
        {
            throw new MortgageRuleViolationException(AccountOperationException.InsufficientFunds,
                FormattableString.Invariant($"{total:0.00} EUR is due; the account doesn't have enough available money."));
        }

        try
        {
            await processor.CollectAsync(mortgage, due, due, today, now, StateChange.UserActor(userId), cancellationToken);
        }
        catch (AccountOperationException ex)
        {
            throw new MortgageRuleViolationException(ex.Code, $"The payment was refused: {ex.Message}");
        }

        await audit.TransitionsAsync(mortgage, cancellationToken);
        return new PaymentResult
        {
            InstallmentsPaid = due.Count,
            AmountPaid = total,
            State = mortgage.State,
            ClosureReason = mortgage.ClosureReason,
            RemainingPrincipal = mortgage.RemainingPrincipal,
            NextDueDate = mortgage.NextDueDate,
        };
    }

    public async Task<MortgageDetails> TerminateAsync(Guid mortgageId, CancellationToken cancellationToken)
    {
        var mortgage = await db.Mortgages.SingleOrDefaultAsync(m => m.Id == mortgageId, cancellationToken)
            ?? throw new MortgageNotFoundException(mortgageId);

        mortgage.Terminate(new StateChange(clock.UtcNow, StateChange.AdminActor, "Terminated by an administrator"));
        await db.SaveOrConflictAsync(cancellationToken);
        await audit.TransitionsAsync(mortgage, cancellationToken);
        return MortgageService.ToDetails(mortgage);
    }
}
