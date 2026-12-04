using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Cards;

/// <summary>Card issuance and management (spec §2.1 Must 7, §9.2, SCR-21; ADR-S006).</summary>
public interface ICardManagementService
{
    /// <summary>Issues a card on the user's own active account. KYC must be Verified (spec §11.1).</summary>
    Task<IssuedCard> IssueAsync(Guid userId, IssueCardRequest request, CancellationToken cancellationToken);

    /// <summary>The user's cards, newest first.</summary>
    Task<IReadOnlyList<CardView>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<CardView> GetAsync(Guid userId, Guid cardId, CancellationToken cancellationToken);

    /// <summary>SCR-21 "Freeze Card (Instant Lock)": payments are declined until unfrozen.</summary>
    Task<CardView> FreezeAsync(Guid userId, Guid cardId, CancellationToken cancellationToken);

    Task<CardView> UnfreezeAsync(Guid userId, Guid cardId, CancellationToken cancellationToken);

    /// <summary>Permanent: a cancelled card can't be used or changed again.</summary>
    Task<CardView> CancelAsync(Guid userId, Guid cardId, CancellationToken cancellationToken);

    /// <summary>Lowering is immediate; raising needs a 2FA code (spec §3.4 high-risk change).</summary>
    Task<CardView> ChangeLimitAsync(Guid userId, Guid cardId, ChangeCardLimitRequest request, CancellationToken cancellationToken);

    /// <summary>SCR-21 "Change Card PIN via SCA". Physical cards only.</summary>
    Task ChangePinAsync(Guid userId, Guid cardId, ChangeCardPinRequest request, CancellationToken cancellationToken);
}

internal sealed class CardManagementService(
    IdentityDbContext db,
    IAccountService accounts,
    IKycStatusService kyc,
    IScaService sca,
    IPasswordHasher<Card> pinHasher,
    IAuditLog audit,
    IClock clock) : ICardManagementService
{
    internal const string ActiveAccountStatus = "Active";

    public async Task<IssuedCard> IssueAsync(Guid userId, IssueCardRequest request, CancellationToken cancellationToken)
    {
        var (type, limit) = ValidateIssue(request);

        if (!await kyc.IsVerifiedAsync(userId, cancellationToken))
        {
            throw new CardRuleViolationException("KYC_NOT_VERIFIED", "Identity verification (KYC) must be completed before getting a card.");
        }

        var account = (await accounts.GetAccountsAsync(userId, cancellationToken)).FirstOrDefault(a => a.Id == request.AccountId)
            ?? throw new CardAccessDeniedException("Cards can only be issued on your own account.");
        if (account.Status != ActiveAccountStatus)
        {
            throw new CardRuleViolationException("ACCOUNT_NOT_ACTIVE", "Cards can only be issued on an active account.");
        }

        var holder = await db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync(cancellationToken)
            ?? throw new IdentityUnauthenticatedException();

        var number = CardNumber.Generate();
        var now = clock.UtcNow;
        var card = new Card
        {
            UserId = userId,
            AccountId = account.Id,
            Type = type,
            HolderName = holder,
            MaskedNumber = CardNumber.Mask(number),
            ExpiryDate = CardRules.ExpiryFor(CardRules.LimitDay(now)),
            DailyLimit = limit,
            CreatedAt = now,
        };
        if (type == CardType.Physical)
        {
            card.PinHash = pinHasher.HashPassword(card, request.Pin!);
        }

        db.Cards.Add(card);
        await db.SaveChangesAsync(cancellationToken);
        await AuditAsync(card, "CARD_ISSUED", $"{type} {card.MaskedNumber} limit={limit}", cancellationToken);

        return new IssuedCard { Card = ToView(card, now), CardNumber = number };
    }

    public async Task<IReadOnlyList<CardView>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var cards = await db.Cards.AsNoTracking().Where(c => c.UserId == userId).OrderByDescending(c => c.CreatedAt).ToListAsync(cancellationToken);
        return cards.Select(c => ToView(c, now)).ToList();
    }

    public async Task<CardView> GetAsync(Guid userId, Guid cardId, CancellationToken cancellationToken) =>
        ToView(await FindOwnAsync(userId, cardId, cancellationToken), clock.UtcNow);

    public Task<CardView> FreezeAsync(Guid userId, Guid cardId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, cardId, card => card.Freeze(), "CARD_FROZEN", cancellationToken);

    public Task<CardView> UnfreezeAsync(Guid userId, Guid cardId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, cardId, card => card.Unfreeze(), "CARD_UNFROZEN", cancellationToken);

    public Task<CardView> CancelAsync(Guid userId, Guid cardId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, cardId, card => card.Cancel(), "CARD_CANCELLED", cancellationToken);

    public async Task<CardView> ChangeLimitAsync(Guid userId, Guid cardId, ChangeCardLimitRequest request, CancellationToken cancellationToken)
    {
        if (request.DailyLimit is not { } limit || !CardRules.IsValidLimit(limit))
        {
            throw Validation("dailyLimit", $"Use an amount above 0 and up to {CardRules.MaxDailyLimit} with at most 2 decimals.");
        }

        var card = await FindOwnAsync(userId, cardId, cancellationToken);
        card.State.EnsureSettingsCanChange("change the limit of");
        if (limit > card.DailyLimit)
        {
            await RequireScaAsync(userId, request.TotpCode, cancellationToken);
        }

        var previous = card.DailyLimit;
        card.DailyLimit = limit;
        await SaveAsync(cancellationToken);
        await AuditAsync(card, "CARD_LIMIT_CHANGED", $"{previous} -> {limit}", cancellationToken);
        return ToView(card, clock.UtcNow);
    }

    public async Task ChangePinAsync(Guid userId, Guid cardId, ChangeCardPinRequest request, CancellationToken cancellationToken)
    {
        var card = await FindOwnAsync(userId, cardId, cancellationToken);
        card.State.EnsureSettingsCanChange("change the PIN of");
        if (card.Type != CardType.Physical)
        {
            throw new CardRuleViolationException("CARD_HAS_NO_PIN", "Virtual cards have no PIN.");
        }

        if (!CardRules.IsAcceptablePin(request.NewPin))
        {
            throw Validation("newPin", "Use 4 digits, not all the same and not a run like 1234.");
        }

        await RequireScaAsync(userId, request.TotpCode, cancellationToken);
        card.PinHash = pinHasher.HashPassword(card, request.NewPin!);
        await SaveAsync(cancellationToken);
        await AuditAsync(card, "CARD_PIN_CHANGED", null, cancellationToken);
    }

    private static (CardType Type, decimal Limit) ValidateIssue(IssueCardRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.AccountId == Guid.Empty)
        {
            errors["accountId"] = ["The account is required."];
        }

        if (request.Type is null)
        {
            errors["type"] = ["Choose Virtual or Physical."];
        }

        var limit = request.DailyLimit ?? CardRules.DefaultDailyLimit;
        if (!CardRules.IsValidLimit(limit))
        {
            errors["dailyLimit"] = [$"Use an amount above 0 and up to {CardRules.MaxDailyLimit} with at most 2 decimals."];
        }

        if (request.Type == CardType.Physical && !CardRules.IsAcceptablePin(request.Pin))
        {
            errors["pin"] = ["A physical card needs a 4-digit PIN, not all the same and not a run like 1234."];
        }
        else if (request.Type == CardType.Virtual && request.Pin is not null)
        {
            errors["pin"] = ["Virtual cards have no PIN."];
        }

        return errors.Count > 0 ? throw new IdentityValidationException(errors) : (request.Type!.Value, limit);
    }

    private async Task<CardView> ChangeAsync(Guid userId, Guid cardId, Action<Card> change, string auditAction, CancellationToken cancellationToken)
    {
        var card = await FindOwnAsync(userId, cardId, cancellationToken);
        change(card);
        await SaveAsync(cancellationToken);
        await AuditAsync(card, auditAction, null, cancellationToken);
        return ToView(card, clock.UtcNow);
    }

    private async Task<Card> FindOwnAsync(Guid userId, Guid cardId, CancellationToken cancellationToken)
    {
        var card = await db.Cards.SingleOrDefaultAsync(c => c.Id == cardId, cancellationToken) ?? throw new CardNotFoundException(cardId);
        return card.UserId == userId ? card : throw new CardAccessDeniedException("This card belongs to someone else.");
    }

    private async Task RequireScaAsync(Guid userId, string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code) || !await sca.VerifyTotpAsync(userId, code, cancellationToken))
        {
            throw new CardRuleViolationException("SCA_FAILED", "Confirm with a valid code from your authenticator app.");
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw InvalidCardStateException.ChangedMeanwhile();
        }
    }

    private Task AuditAsync(Card card, string action, string? details, CancellationToken cancellationToken) =>
        audit.LogAsync(card.UserId, action, "Card", card.Id.ToString(), details, cancellationToken);

    private static IdentityValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });

    internal static CardView ToView(Card card, DateTimeOffset now) => new()
    {
        Id = card.Id,
        AccountId = card.AccountId,
        Type = card.Type,
        Status = card.Status,
        MaskedNumber = card.MaskedNumber,
        HolderName = card.HolderName,
        ExpiryDate = card.ExpiryDate,
        DailyLimit = card.DailyLimit,
        SpentToday = card.SpentOn(CardRules.LimitDay(now)),
        HasPin = card.PinHash is not null,
        CreatedAt = card.CreatedAt,
    };
}
