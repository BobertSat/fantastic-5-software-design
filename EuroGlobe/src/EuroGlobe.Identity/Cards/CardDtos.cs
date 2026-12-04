namespace EuroGlobe.Identity.Cards;

/// <summary><c>POST /api/cards</c> (spec §9.3: <c>account_id</c>, <c>type</c>, <c>daily_limit</c>).</summary>
public sealed class IssueCardRequest
{
    public Guid AccountId { get; init; }

    public CardType? Type { get; init; }

    /// <summary>EUR per day, up to 10,000. Default 1,500 (SCR-21).</summary>
    public decimal? DailyLimit { get; init; }

    /// <summary>4-digit PIN. Required for a physical card, not allowed for a virtual one.</summary>
    public string? Pin { get; init; }
}

/// <summary>A card as SCR-21 shows it.</summary>
public sealed class CardView
{
    public required Guid Id { get; init; }

    public required Guid AccountId { get; init; }

    public required CardType Type { get; init; }

    public required CardStatus Status { get; init; }

    /// <summary>e.g. <c>****4421</c></summary>
    public required string MaskedNumber { get; init; }

    public required string HolderName { get; init; }

    public required DateOnly ExpiryDate { get; init; }

    public required decimal DailyLimit { get; init; }

    /// <summary>Already authorised today (Lithuanian calendar day).</summary>
    public required decimal SpentToday { get; init; }

    public required bool HasPin { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>The issuance response: the card, plus its full number shown this one time only (ADR-S006).</summary>
public sealed class IssuedCard
{
    public required CardView Card { get; init; }

    public required string CardNumber { get; init; }
}

/// <summary><c>PUT /api/cards/{id}/limit</c>. Raising the limit needs a 2FA code.</summary>
public sealed class ChangeCardLimitRequest
{
    public decimal? DailyLimit { get; init; }

    public string? TotpCode { get; init; }
}

/// <summary><c>POST /api/cards/{id}/pin</c>: SCR-21 "Change Card PIN via SCA".</summary>
public sealed class ChangeCardPinRequest
{
    public string? NewPin { get; init; }

    public string? TotpCode { get; init; }
}
