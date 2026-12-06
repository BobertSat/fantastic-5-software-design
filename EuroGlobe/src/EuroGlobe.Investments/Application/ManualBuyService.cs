using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using static EuroGlobe.Investments.Application.TradeSupport;

namespace EuroGlobe.Investments.Application;

// SCR-23 "Invest": the user buys an asset for a EUR amount from their own account (ADR-I008).
public interface IManualBuyService
{
    Task<OrderView> BuyAsync(Guid userId, BuyRequest request, CancellationToken cancellationToken = default);
}

public sealed record BuyRequest(string Asset, decimal AmountEur, string? TotpCode, Guid? AccountId = null);

// 1. Validate; the user must be KYC-verified.
// 2. Pick the account (the given one, or the oldest active individual EUR account) and get a fresh price.
// 3. Confirm with a 2FA code (SCA). A code works once, so a double-click can't buy twice.
// 4. Debit the account once, the order id as the ledger reference.
// 5. Save the order and holding. If that keeps failing, the money is credited back.
internal sealed class ManualBuyService(
    InvestmentsDbContext db,
    TradeSupport trade,
    IAccountService accounts,
    IClock clock,
    ILogger<ManualBuyService> logger) : IManualBuyService
{
    public const decimal MinAmountEur = 1m;
    public const decimal MaxAmountEur = 10_000m;
    internal const int MaxAttempts = 3;

    public async Task<OrderView> BuyAsync(Guid userId, BuyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var asset = Validate(request);

        await trade.RequireVerifiedAsync(userId, cancellationToken);
        var account = await trade.FindAccountAsync(userId, request.AccountId, cancellationToken);
        var price = await trade.FreshPriceAsync(asset.Symbol, cancellationToken);
        await trade.ConfirmAsync(userId, request.TotpCode!, cancellationToken);

        var order = InvestmentOrder.CreateManual(userId, asset.Symbol, request.AmountEur, price.PriceEur, clock.UtcNow);
        await DebitAsync(account.Id, order, cancellationToken);

        // The money is gone now: finish (or refund) even if the caller cancels.
        await SaveOrRefundAsync(account.Id, order);
        await trade.AuditAsync(userId, "INVESTMENT_BOUGHT", order,
            $"{Eur(order.AmountEur)} {Currency}: {order.AssetSymbol} {Units(order.Units)} at {Eur(order.PriceEur)}");

        return View(order);
    }

    private Asset Validate(BuyRequest request)
    {
        var asset = trade.FindAsset(request.Asset);

        if (request.AmountEur is < MinAmountEur or > MaxAmountEur || decimal.Round(request.AmountEur, 2) != request.AmountEur)
        {
            throw new InvestmentValidationException("amountEur",
                $"Must be between {Eur(MinAmountEur)} and {Eur(MaxAmountEur)} EUR, with at most 2 decimals.");
        }

        RequireCode(request.TotpCode);
        return asset;
    }

    private async Task DebitAsync(Guid accountId, InvestmentOrder order, CancellationToken cancellationToken)
    {
        LedgerLine[] lines = [new(order.AmountEur, LedgerEntryType.Withdrawal, $"Investment: {order.AssetSymbol}")];

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await accounts.DebitAsync(accountId, lines, order.Id, cancellationToken);
                return;
            }
            catch (AccountOperationException ex) when (ex.Code == AccountOperationException.ConcurrentUpdate && attempt < MaxAttempts)
            {
                logger.LogDebug("Account {AccountId} changed meanwhile; retrying the investment debit.", accountId);
            }
            catch (AccountOperationException ex)
            {
                // INSUFFICIENT_FUNDS, ACCOUNT_NOT_ACTIVE, ...: nothing was charged.
                throw new InvestmentRuleException(ex.Code, ex.Message);
            }
        }
    }

    private async Task SaveOrRefundAsync(Guid accountId, InvestmentOrder order)
    {
        for (var attempt = 1; ; attempt++)
        {
            // Start from the database each time: a round-up of the same user may have changed the holdings.
            db.ChangeTracker.Clear();
            await using var transaction = await PortfolioLock.BeginAsync(db, order.UserId);
            var portfolio = await db.Portfolios.Include(p => p.Holdings).SingleOrDefaultAsync(p => p.UserId == order.UserId);
            if (portfolio is null)
            {
                portfolio = new InvestmentPortfolio(order.UserId);
                db.Portfolios.Add(portfolio);
            }

            db.Orders.Add(order);
            portfolio.ApplyOrder(order);

            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                return;
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && (ex is DbUpdateConcurrencyException || IsUniqueViolation(ex)))
            {
                logger.LogDebug("Holdings of user {UserId} changed meanwhile; retrying order {OrderId}.", order.UserId, order.Id);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Order {OrderId} was charged but could not be saved; refunding.", order.Id);
                await transaction.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();
                await RefundAsync(accountId, order);
                throw new InvestmentUnavailableException(InvestmentException.InvestingFailed,
                    "The investment could not be completed. The money was returned to your account.");
            }
        }
    }

    private async Task RefundAsync(Guid accountId, InvestmentOrder order)
    {
        try
        {
            await accounts.CreditAsync(accountId, order.AmountEur, $"Investment refund: {order.AssetSymbol}", CancellationToken.None);
            await trade.AuditAsync(order.UserId, "INVESTMENT_REFUNDED", order, $"{Eur(order.AmountEur)} {Currency}: {InvestmentException.InvestingFailed}");
        }
        catch (Exception ex)
        {
            // The ledger has the debit with this order id as reference, so support can find and return it.
            logger.LogCritical(ex, "Refund of {Amount} EUR for order {OrderId} to account {AccountId} failed.", order.AmountEur, order.Id, accountId);
            await trade.AuditAsync(order.UserId, "INVESTMENT_REFUND_FAILED", order, $"{Eur(order.AmountEur)} {Currency} to account {accountId}");
        }
    }

    internal static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
