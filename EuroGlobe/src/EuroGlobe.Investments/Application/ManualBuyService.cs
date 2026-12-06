using System.Globalization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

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
    IAssetCatalog catalog,
    IMarketPriceService prices,
    IAccountService accounts,
    IKycStatusService kyc,
    IScaService sca,
    IAuditLog audit,
    IClock clock,
    ILogger<ManualBuyService> logger) : IManualBuyService
{
    public const string Currency = "EUR";
    public const decimal MinAmountEur = 1m;
    public const decimal MaxAmountEur = 10_000m;
    internal const int MaxAttempts = 3;

    public async Task<OrderView> BuyAsync(Guid userId, BuyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var asset = Validate(request);

        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new InvestmentRuleException(InvestmentException.KycNotVerified, "Complete identity verification before investing.");
        }

        var account = await FindAccountAsync(userId, request.AccountId, cancellationToken);
        var price = await FreshPriceAsync(asset.Symbol, cancellationToken);

        // Last check before money moves, so a wrong request doesn't use up the user's code.
        if (!await sca.VerifyTotpAsync(userId, request.TotpCode!, cancellationToken))
        {
            throw new InvestmentForbiddenException(InvestmentException.InvalidTotp, "The confirmation code is not valid.");
        }

        var order = InvestmentOrder.CreateManual(userId, asset.Symbol, request.AmountEur, price.PriceEur, clock.UtcNow);
        await DebitAsync(account.Id, order, cancellationToken);

        // The money is gone now: finish (or refund) even if the caller cancels.
        await SaveOrRefundAsync(account.Id, order);
        await AuditAsync(userId, "INVESTMENT_BOUGHT", order,
            $"{Eur(order.AmountEur)} {Currency}: {order.AssetSymbol} {order.Units.ToString(CultureInfo.InvariantCulture)} at {Eur(order.PriceEur)}");

        return new OrderView(order.Id, order.AssetSymbol, order.AmountEur, order.PriceEur, order.Units, order.Source, null, order.ExecutedAt);
    }

    private Asset Validate(BuyRequest request)
    {
        var asset = string.IsNullOrWhiteSpace(request.Asset) ? null : catalog.Find(request.Asset);
        if (asset is null)
        {
            throw new InvestmentValidationException("asset",
                $"Unknown asset. Choose one of: {string.Join(", ", catalog.GetAll().Select(a => a.Symbol))}.");
        }

        if (request.AmountEur is < MinAmountEur or > MaxAmountEur || decimal.Round(request.AmountEur, 2) != request.AmountEur)
        {
            throw new InvestmentValidationException("amountEur",
                $"Must be between {Eur(MinAmountEur)} and {Eur(MaxAmountEur)} EUR, with at most 2 decimals.");
        }

        if (string.IsNullOrWhiteSpace(request.TotpCode))
        {
            throw new InvestmentValidationException("totpCode", "Enter the code from your authenticator app.");
        }

        return asset;
    }

    private async Task<AccountSummary> FindAccountAsync(Guid userId, Guid? accountId, CancellationToken cancellationToken)
    {
        var own = await accounts.GetAccountsAsync(userId, cancellationToken);

        if (accountId is null)
        {
            return own.FirstOrDefault(IsUsable)
                ?? throw new InvestmentRuleException(InvestmentException.NoEurAccount, "You need an active EUR account to invest.");
        }

        // Someone else's account looks the same as a missing one.
        var account = own.FirstOrDefault(a => a.Id == accountId)
            ?? throw new InvestmentNotFoundException(InvestmentException.AccountNotFound, "Account not found.");

        return IsUsable(account)
            ? account
            : throw new InvestmentRuleException(InvestmentException.NoEurAccount, "Investments are paid from an active individual EUR account.");
    }

    private static bool IsUsable(AccountSummary a) => a is { Currency: Currency, Type: "Individual", Status: "Active" };

    // A real buy needs a current price: a stale fallback price (ADR-I003) is fine to show, not to trade at.
    private async Task<MarketPrice> FreshPriceAsync(string symbol, CancellationToken cancellationToken)
    {
        try
        {
            var price = await prices.GetCurrentPriceAsync(symbol, cancellationToken);
            if (!price.IsStale)
            {
                return price;
            }
        }
        catch (PriceUnavailableException)
        {
        }

        throw new InvestmentUnavailableException(InvestmentException.PriceUnavailable,
            $"No current price for {symbol} right now. Nothing was charged; try again in a minute.");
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
            await AuditAsync(order.UserId, "INVESTMENT_REFUNDED", order, $"{Eur(order.AmountEur)} {Currency}: {InvestmentException.InvestingFailed}");
        }
        catch (Exception ex)
        {
            // The ledger has the debit with this order id as reference, so support can find and return it.
            logger.LogCritical(ex, "Refund of {Amount} EUR for order {OrderId} to account {AccountId} failed.", order.AmountEur, order.Id, accountId);
            await AuditAsync(order.UserId, "INVESTMENT_REFUND_FAILED", order, $"{Eur(order.AmountEur)} {Currency} to account {accountId}");
        }
    }

    private async Task AuditAsync(Guid userId, string action, InvestmentOrder order, string details)
    {
        try
        {
            await audit.LogAsync(userId, action, "InvestmentOrder", order.Id.ToString(), details, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not write the audit entry {Action} for order {OrderId}.", action, order.Id);
        }
    }

    private static string Eur(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
