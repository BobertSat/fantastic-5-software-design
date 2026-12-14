using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Allocation;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Globalization;

namespace EuroGlobe.Investments.RoundUps;

// Charges and invests the round-up of one card payment (ADR-I001, ADR-I006). Payments charges only the purchase.
//
// 1. Only EUR payments with a round-up, and only for users who turned round-ups on.
// 2. Claim the payment (receipt keyed by transaction id): a replayed event stops here.
// 3. Price every asset of the split. If one price is missing, nothing is charged.
// 4. Charge the account once, with a RoundUp ledger line referencing the payment.
// 5. Save the orders and holdings; the receipt becomes Completed.
internal sealed class RoundUpInvestor(
    InvestmentsDbContext db,
    IAccountService accounts,
    IMarketPriceService prices,
    IAuditLog audit,
    IClock clock,
    ILogger<RoundUpInvestor> logger)
{
    public const string Currency = "EUR";
    public const string LedgerDescription = "Round-up investment";

    public const string PriceUnavailable = "PRICE_UNAVAILABLE";
    public const string NoEurAccount = "NO_EUR_ACCOUNT";
    public const string DebitFailed = "DEBIT_FAILED";
    public const string InvestingFailed = "INVESTING_FAILED";

    // CONCURRENT_UPDATE from Accounts and parallel round-ups of one user on the same holding are retried.
    internal const int MaxAttempts = 3;

    public async Task InvestAsync(PaymentCompleted payment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        // Spec §9.4: RoundedAmount = 0 means a whole-euro (or non-EUR) payment, nothing to invest.
        if (payment.RoundedAmount <= 0 || payment.Currency != Currency)
        {
            return;
        }

        // Opt-in: no settings or turned off means no money is taken and no price API is called.
        var settings = await db.RoundUpSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == payment.UserId, cancellationToken);
        var amount = settings is null ? 0m : Math.Round(settings.ApplyTo(payment.RoundedAmount), 2);
        if (settings is null || amount <= 0)
        {
            return;
        }

        var receipt = await ClaimAsync(payment, amount, cancellationToken);
        if (receipt is null)
        {
            return;
        }

        var orders = await PriceAsync(receipt, AllocationStrategyFactory.For(settings).Allocate(amount), cancellationToken);
        if (orders is null)
        {
            return;
        }

        if (!await ChargeAsync(receipt, payment.AccountId, cancellationToken))
        {
            return;
        }

        // The money is gone now: finish even if the caller cancels.
        await InvestChargedAsync(receipt.TransactionId, orders);
    }

    private async Task<RoundUpReceipt?> ClaimAsync(PaymentCompleted payment, decimal amount, CancellationToken cancellationToken)
    {
        var receipt = RoundUpReceipt.Claim(payment.TransactionId, payment.UserId, payment.RoundedAmount, amount, clock.UtcNow);
        db.RoundUpReceipts.Add(receipt);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return receipt;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            logger.LogInformation("Round-up of payment {TransactionId} was already handled; ignoring the replay.", payment.TransactionId);
            db.ChangeTracker.Clear();
            return null;
        }
    }

    private async Task<List<(string Asset, decimal AmountEur, decimal PriceEur)>?> PriceAsync(
        RoundUpReceipt receipt, IReadOnlyList<AllocationResult> parts, CancellationToken cancellationToken)
    {
        var orders = new List<(string, decimal, decimal)>();

        foreach (var part in parts)
        {
            try
            {
                var price = await prices.GetCurrentPriceAsync(part.AssetSymbol, cancellationToken);
                orders.Add((part.AssetSymbol, part.AmountEur, price.PriceEur));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "No price for {Asset}; round-up of payment {TransactionId} is not charged.", part.AssetSymbol, receipt.TransactionId);
                await EndAsync(receipt, r => r.MarkFailed(PriceUnavailable, clock.UtcNow), "ROUND_UP_FAILED");
                return null;
            }
        }

        return orders;
    }

    private async Task<bool> ChargeAsync(RoundUpReceipt receipt, Guid? cardAccountId, CancellationToken cancellationToken)
    {
        var account = await FindAccountAsync(receipt.UserId, cardAccountId, cancellationToken);
        if (account is null)
        {
            await EndAsync(receipt, r => r.MarkSkipped(NoEurAccount, clock.UtcNow), "ROUND_UP_SKIPPED");
            return false;
        }

        LedgerLine[] lines = [new(receipt.AmountEur, LedgerEntryType.RoundUp, LedgerDescription)];

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await accounts.DebitAsync(account.Id, lines, receipt.TransactionId, cancellationToken);
                break;
            }
            catch (AccountOperationException ex) when (ex.Code == AccountOperationException.ConcurrentUpdate && attempt < MaxAttempts)
            {
                logger.LogDebug("Account {AccountId} changed meanwhile; retrying the round-up debit.", account.Id);
            }
            catch (AccountOperationException ex)
            {
                // Expected refusals (INSUFFICIENT_FUNDS, KYC_NOT_VERIFIED, ...): the payment itself already went through.
                await EndAsync(receipt, r => r.MarkSkipped(ex.Code, clock.UtcNow), "ROUND_UP_SKIPPED");
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Round-up debit for payment {TransactionId} failed unexpectedly.", receipt.TransactionId);
                await EndAsync(receipt, r => r.MarkFailed(DebitFailed, clock.UtcNow), "ROUND_UP_FAILED");
                return false;
            }
        }

        receipt.MarkCharged(account.Id, clock.UtcNow);
        await db.SaveChangesAsync(CancellationToken.None);
        return true;
    }

    // The card's own account, where the purchase was paid. If it can't take a EUR round-up (USD, blocked, or not the
    // user's) or the event doesn't say: the user's oldest active individual EUR account, as before (ADR-I001).
    private async Task<AccountSummary?> FindAccountAsync(Guid userId, Guid? cardAccountId, CancellationToken cancellationToken)
    {
        var all = await accounts.GetAccountsAsync(userId, cancellationToken);

        return all.FirstOrDefault(a => a.Id == cardAccountId && IsUsable(a)) ?? all.FirstOrDefault(IsUsable);
    }

    private static bool IsUsable(AccountSummary a) => a is { Currency: Currency, Type: "Individual", Status: "Active" };

    private async Task InvestChargedAsync(Guid transactionId, List<(string Asset, decimal AmountEur, decimal PriceEur)> orders)
    {
        for (var attempt = 1; ; attempt++)
        {
            // Start from the database each time: another round-up of the same user may have changed the holdings.
            db.ChangeTracker.Clear();
            var receipt = await db.RoundUpReceipts.SingleAsync(r => r.TransactionId == transactionId);
            await using var transaction = await PortfolioLock.BeginAsync(db, receipt.UserId);
            var portfolio = await db.Portfolios.Include(p => p.Holdings).SingleOrDefaultAsync(p => p.UserId == receipt.UserId);
            if (portfolio is null)
            {
                portfolio = new InvestmentPortfolio(receipt.UserId);
                db.Portfolios.Add(portfolio);
            }

            foreach (var (asset, amountEur, priceEur) in orders)
            {
                var order = InvestmentOrder.CreateRoundUp(receipt.UserId, transactionId, asset, amountEur, priceEur, clock.UtcNow);
                db.Orders.Add(order);
                portfolio.ApplyOrder(order);
            }

            receipt.MarkCompleted(clock.UtcNow);

            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                await AuditAsync(receipt, "ROUND_UP_INVESTED", string.Join(", ", orders.Select(o => $"{o.Asset} {Eur(o.AmountEur)}")));
                return;
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && (ex is DbUpdateConcurrencyException || IsUniqueViolation(ex)))
            {
                logger.LogDebug("Holdings of user {UserId} changed meanwhile; retrying round-up {TransactionId}.", receipt.UserId, transactionId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Round-up {TransactionId} was charged but its orders could not be saved.", transactionId);
                // The failed transaction can't run more commands; the receipt is updated outside it.
                await transaction.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();
                var charged = await db.RoundUpReceipts.SingleAsync(r => r.TransactionId == transactionId);
                charged.MarkInvestingFailed(InvestingFailed, clock.UtcNow);
                await db.SaveChangesAsync(CancellationToken.None);
                await AuditAsync(charged, "ROUND_UP_INVESTING_FAILED", InvestingFailed);
                return;
            }
        }
    }

    // Ends a claimed receipt without charging anything.
    private async Task EndAsync(RoundUpReceipt receipt, Action<RoundUpReceipt> end, string auditAction)
    {
        end(receipt);
        await db.SaveChangesAsync(CancellationToken.None);
        await AuditAsync(receipt, auditAction, receipt.ReasonCode);
    }

    private async Task AuditAsync(RoundUpReceipt receipt, string action, string? details)
    {
        try
        {
            await audit.LogAsync(receipt.UserId, action, "RoundUp", receipt.TransactionId.ToString(),
                $"{Eur(receipt.AmountEur)} {Currency}{(details is null ? "" : $": {details}")}", CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The round-up itself is saved; a missing audit line must not undo or repeat it.
            logger.LogError(ex, "Could not write the audit entry {Action} for round-up {TransactionId}.", action, receipt.TransactionId);
        }
    }

    private static string Eur(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
