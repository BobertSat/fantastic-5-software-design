using System.Globalization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Investments.Application;

// The checks buying (ADR-I008) and selling (ADR-I010) share: same account rules, same price rules, same confirmation.
internal sealed class TradeSupport(
    IAssetCatalog catalog,
    IMarketPriceService prices,
    IAccountService accounts,
    IKycStatusService kyc,
    IScaService sca,
    IAuditLog audit,
    ILogger<TradeSupport> logger)
{
    public const string Currency = "EUR";

    public Asset FindAsset(string? symbol) =>
        (string.IsNullOrWhiteSpace(symbol) ? null : catalog.Find(symbol))
        ?? throw new InvestmentValidationException("asset",
            $"Unknown asset. Choose one of: {string.Join(", ", catalog.GetAll().Select(a => a.Symbol))}.");

    public static void RequireCode(string? totpCode)
    {
        if (string.IsNullOrWhiteSpace(totpCode))
        {
            throw new InvestmentValidationException("totpCode", "Enter the code from your authenticator app.");
        }
    }

    public async Task RequireVerifiedAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new InvestmentRuleException(InvestmentException.KycNotVerified, "Complete identity verification before investing.");
        }
    }

    // The given account, or the oldest active individual EUR account.
    public async Task<AccountSummary> FindAccountAsync(Guid userId, Guid? accountId, CancellationToken cancellationToken)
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

    // A trade needs a current price: a stale fallback price (ADR-I003) is fine to show, not to trade at.
    public async Task<MarketPrice> FreshPriceAsync(string symbol, CancellationToken cancellationToken)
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
            $"No current price for {symbol} right now. Nothing was changed; try again in a minute.");
    }

    // Last check before anything moves, so a wrong request doesn't use up the user's code.
    public async Task ConfirmAsync(Guid userId, string totpCode, CancellationToken cancellationToken)
    {
        if (!await sca.VerifyTotpAsync(userId, totpCode, cancellationToken))
        {
            throw new InvestmentForbiddenException(InvestmentException.InvalidTotp, "The confirmation code is not valid.");
        }
    }

    // A failing audit log never undoes a trade.
    public async Task AuditAsync(Guid userId, string action, InvestmentOrder order, string details)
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

    public static OrderView View(InvestmentOrder order) =>
        new(order.Id, order.AssetSymbol, order.Side, order.AmountEur, order.PriceEur, order.Units, order.Source, order.SourceTransactionId, order.ExecutedAt);

    public static string Eur(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    public static string Units(decimal units) => units.ToString(CultureInfo.InvariantCulture);

    private static bool IsUsable(AccountSummary a) => a is { Currency: Currency, Type: "Individual", Status: "Active" };
}
