namespace EuroGlobe.Identity.Cards;

/// <summary>Spec §2.1 Must 7 "physical and virtual" cards. All cards are debit cards on an account (ADR-S006).</summary>
public enum CardType
{
    Virtual,
    Physical,
}

/// <summary>
/// SCR-21 / Table 8.6: ACTIVE ↔ FROZEN; Cancelled is final. <c>euroglobe.sql</c> calls the frozen state BLOCKED (ADR-S006).
/// </summary>
public enum CardStatus
{
    Active,
    Frozen,
    Cancelled,
}

/// <summary>A payment card (table <c>identity.cards</c>; <c>euroglobe.sql</c> <c>cards</c> plus the limit and PIN).</summary>
internal sealed class Card
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    /// <summary>The account payments are taken from (member 2's module; no foreign key, ADR-M001).</summary>
    public Guid AccountId { get; set; }

    public CardType Type { get; set; }

    public CardStatus Status { get; set; } = CardStatus.Active;

    /// <summary>Printed name, copied from the user at issuance (SCR-21 "Jonas Kazlauskas").</summary>
    public string HolderName { get; set; } = "";

    /// <summary><c>euroglobe.sql</c> <c>card_number_masked</c>, e.g. <c>****4421</c>. The full number is never stored.</summary>
    public string MaskedNumber { get; set; } = "";

    public DateOnly ExpiryDate { get; set; }

    public decimal DailyLimit { get; set; }

    /// <summary>The Lithuanian calendar day <see cref="SpentOnDay"/> belongs to.</summary>
    public DateOnly? SpendingDay { get; set; }

    /// <summary>Amount authorised on <see cref="SpendingDay"/>; counts against <see cref="DailyLimit"/>.</summary>
    public decimal SpentOnDay { get; set; }

    /// <summary>Hashed 4-digit PIN; physical cards only.</summary>
    public string? PinHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint Version { get; set; }

    public CardState State => CardState.For(Status);

    public decimal SpentOn(DateOnly day) => SpendingDay == day ? SpentOnDay : 0m;

    public void Freeze() => Status = State.Freeze();

    public void Unfreeze() => Status = State.Unfreeze();

    public void Cancel() => Status = State.Cancel();

    /// <summary>Counts an authorised payment against the day's limit.</summary>
    public void Reserve(decimal amount, DateOnly day)
    {
        SpentOnDay = SpentOn(day) + amount;
        SpendingDay = day;
    }

    /// <summary>Gives back an amount reserved today, e.g. when the debit after authorisation failed.</summary>
    public void Release(decimal amount, DateOnly day)
    {
        if (SpendingDay == day)
        {
            SpentOnDay = Math.Max(0m, SpentOnDay - amount);
        }
    }
}
