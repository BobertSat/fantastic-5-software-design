using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Cards;

/// <summary>
/// The shared <see cref="ICardService"/> used by the Payments module (spec §11.1 "Card frozen? Payments rejected";
/// ADR-S006). An approved check reserves the amount against the card's daily limit, like a card authorisation.
/// </summary>
internal sealed class CardPaymentAuthorizer(IdentityDbContext db, IAuditLog audit, IClock clock) : ICardService
{
    internal const string DeclinedAuditAction = "CARD_PAYMENT_DECLINED";

    public async Task<CardValidationResult> ValidateForPaymentAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var card = await LockAsync(cardId, cancellationToken);
        if (card is null)
        {
            return new CardValidationResult(false, Guid.Empty, Guid.Empty, "CARD_NOT_FOUND");
        }

        var today = CardRules.LimitDay(clock.UtcNow);
        var reason = amount <= 0 ? "INVALID_AMOUNT"
            : card.State.PaymentDeclineReason
            ?? (today > card.ExpiryDate ? "CARD_EXPIRED"
            : card.SpentOn(today) + amount > card.DailyLimit ? "DAILY_LIMIT_EXCEEDED"
            : null);

        if (reason is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            await audit.LogAsync(card.UserId, DeclinedAuditAction, "Card", card.Id.ToString(), $"{reason} amount={amount}", cancellationToken);
            return new CardValidationResult(false, card.AccountId, card.UserId, reason);
        }

        card.Reserve(amount, today);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new CardValidationResult(true, card.AccountId, card.UserId);
    }

    public async Task ReleaseAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var card = await LockAsync(cardId, cancellationToken);
        if (card is null || amount <= 0)
        {
            return;
        }

        card.Release(amount, CardRules.LimitDay(clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Row lock until the transaction ends, so parallel payments on one card are checked one after another.</summary>
    private Task<Card?> LockAsync(Guid cardId, CancellationToken cancellationToken) =>
        db.Cards.FromSqlInterpolated($"SELECT *, xmin FROM identity.cards WHERE id = {cardId} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
}
