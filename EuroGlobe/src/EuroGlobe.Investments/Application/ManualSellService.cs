using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static EuroGlobe.Investments.Application.TradeSupport;

namespace EuroGlobe.Investments.Application;

// SCR-23: the user sells units of an asset; the EUR goes to their own account (ADR-I010).
public interface IManualSellService
{
    Task<OrderView> SellAsync(Guid userId, SellRequest request, CancellationToken cancellationToken = default);
}

// Either a number of units, or All = true to sell the whole holding (units that came in meanwhile included).
public sealed record SellRequest(string Asset, decimal? Units, bool All, string? TotpCode, Guid? AccountId = null);

// 1. Validate; the user must be KYC-verified; pick the account; the user must own enough units.
// 2. Get a fresh price; the payout must be at least 0.01 EUR. Confirm with a 2FA code (SCA).
// 3. Under the portfolio lock: take the units out and save the sell order.
// 4. Pay the EUR out. If that fails, the units are put back and the order removed.
internal sealed class ManualSellService(
    InvestmentsDbContext db,
    TradeSupport trade,
    IAccountService accounts,
    IClock clock,
    ILogger<ManualSellService> logger) : IManualSellService
{
    public const int UnitDecimals = 10;
    internal const int MaxAttempts = 3;

    public async Task<OrderView> SellAsync(Guid userId, SellRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var asset = Validate(request);

        await trade.RequireVerifiedAsync(userId, cancellationToken);
        var account = await trade.FindAccountAsync(userId, request.AccountId, cancellationToken);
        var owned = await OwnedUnitsAsync(userId, asset.Symbol, cancellationToken);
        var units = request.All ? owned : request.Units!.Value;
        RequireOwned(asset.Symbol, units, owned);

        var price = await trade.FreshPriceAsync(asset.Symbol, cancellationToken);
        RequirePayout(units, price.PriceEur);
        await trade.ConfirmAsync(userId, request.TotpCode!, cancellationToken);

        // From here on, finish (or undo) even if the caller cancels.
        var (order, costBasis) = await SaveSaleAsync(userId, asset.Symbol, request.All ? null : units, price.PriceEur);
        await PayOutOrUndoAsync(account.Id, order, costBasis);
        await trade.AuditAsync(userId, "INVESTMENT_SOLD", order,
            $"{order.AssetSymbol} {Units(order.Units)} at {Eur(order.PriceEur)}: {Eur(order.AmountEur)} {Currency} paid out");

        return View(order);
    }

    private Asset Validate(SellRequest request)
    {
        var asset = trade.FindAsset(request.Asset);

        if (!request.All && (request.Units is not > 0m || decimal.Round(request.Units.Value, UnitDecimals) != request.Units.Value))
        {
            throw new InvestmentValidationException("units", $"Enter how many units to sell (more than 0, at most {UnitDecimals} decimals), or sell all.");
        }

        RequireCode(request.TotpCode);
        return asset;
    }

    private async Task<decimal> OwnedUnitsAsync(Guid userId, string symbol, CancellationToken cancellationToken) =>
        await db.Holdings.AsNoTracking()
            .Where(h => h.UserId == userId && h.AssetSymbol == symbol)
            .Select(h => (decimal?)h.Units)
            .SingleOrDefaultAsync(cancellationToken) ?? 0m;

    private static void RequireOwned(string symbol, decimal units, decimal owned)
    {
        if (owned <= 0m)
        {
            throw new InvestmentRuleException(InvestmentException.NothingToSell, $"You don't own any {symbol}.");
        }

        if (units > owned)
        {
            throw new InvestmentRuleException(InvestmentException.InsufficientUnits, $"You own only {Units(owned)} {symbol}.");
        }
    }

    private static void RequirePayout(decimal units, decimal priceEur)
    {
        if (InvestmentOrder.SaleProceeds(units, priceEur) <= 0m)
        {
            throw new InvestmentRuleException(InvestmentException.SaleTooSmall, "These units are worth less than 0.01 EUR. Sell more units, or sell all.");
        }
    }

    // units null = everything owned at this moment.
    private async Task<(InvestmentOrder Order, decimal CostBasis)> SaveSaleAsync(Guid userId, string symbol, decimal? units, decimal priceEur)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await PortfolioLock.BeginAsync(db, userId);
            var portfolio = await db.Portfolios.Include(p => p.Holdings).SingleOrDefaultAsync(p => p.UserId == userId);

            // Checked again under the lock: another sale may have taken the units meanwhile.
            var owned = portfolio?.FindHolding(symbol)?.Units ?? 0m;
            var selling = units ?? owned;
            RequireOwned(symbol, selling, owned);
            RequirePayout(selling, priceEur);

            var order = InvestmentOrder.CreateSale(userId, symbol, selling, priceEur, clock.UtcNow);
            var costBasis = portfolio!.Sell(symbol, selling);
            db.Orders.Add(order);

            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                return (order, costBasis);
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts && ex is DbUpdateConcurrencyException)
            {
                logger.LogDebug("Holdings of user {UserId} changed meanwhile; retrying the sale.", userId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sale of {Units} {Asset} for user {UserId} could not be saved.", selling, symbol, userId);
                throw new InvestmentUnavailableException(InvestmentException.SellingFailed, "The sale could not be completed. Nothing was sold.");
            }
        }
    }

    private async Task PayOutOrUndoAsync(Guid accountId, InvestmentOrder order, decimal costBasis)
    {
        try
        {
            await accounts.CreditAsync(accountId, order.AmountEur, $"Investment sale: {order.AssetSymbol}", CancellationToken.None);
            return;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Payout of sale {OrderId} to account {AccountId} failed; putting the units back.", order.Id, accountId);
        }

        try
        {
            await UndoSaleAsync(order, costBasis);
            await trade.AuditAsync(order.UserId, "INVESTMENT_SALE_UNDONE", order, $"{Eur(order.AmountEur)} {Currency}: payout failed");
        }
        catch (Exception ex)
        {
            // The units are gone and no money was paid: support must pay out the order (its id is in the audit log).
            logger.LogCritical(ex, "Sale {OrderId} was not paid out and could not be undone: {Amount} EUR owed to account {AccountId}.", order.Id, order.AmountEur, accountId);
            await trade.AuditAsync(order.UserId, "INVESTMENT_SALE_PAYOUT_FAILED", order, $"{Eur(order.AmountEur)} {Currency} owed to account {accountId}");
        }

        throw new InvestmentUnavailableException(InvestmentException.SellingFailed, "The sale could not be paid out. Nothing was sold.");
    }

    private async Task UndoSaleAsync(InvestmentOrder order, decimal costBasis)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            await using var transaction = await PortfolioLock.BeginAsync(db, order.UserId);
            var portfolio = await db.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.UserId == order.UserId);
            portfolio.UndoSell(order.AssetSymbol, order.Units, costBasis);
            await db.Orders.Where(o => o.Id == order.Id).ExecuteDeleteAsync(CancellationToken.None);

            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
                await transaction.CommitAsync(CancellationToken.None);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                logger.LogDebug("Holdings of user {UserId} changed meanwhile; retrying the undo of sale {OrderId}.", order.UserId, order.Id);
            }
        }
    }
}
