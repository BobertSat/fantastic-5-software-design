using EuroGlobe.Identity.Audit;

namespace EuroGlobe.Identity.Tests.Audit;

public sealed class AuditHashTests
{
    private static AuditEntry Entry() => new()
    {
        UserId = Guid.Parse("01a23d8f-5339-7118-b66d-0a522ddd2018"),
        Action = "LOGIN_SUCCEEDED",
        EntityType = "User",
        EntityId = "01a23d8f-5339-7118-b66d-0a522ddd2018",
        Details = null,
        OccurredAt = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero),
    };

    [Fact]
    public void Compute_IsA64CharacterHexSha256_AndDeterministic()
    {
        var hash = AuditHash.Compute(AuditHash.Genesis, Entry());

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, AuditHash.Compute(AuditHash.Genesis, Entry()));
        Assert.Equal(new string('0', 64), AuditHash.Genesis);
    }

    public static TheoryData<string> ChangedFields => ["previous", "user", "action", "entityType", "entityId", "details", "time"];

    [Theory]
    [MemberData(nameof(ChangedFields))]
    public void Compute_AnyChangedField_GivesAnotherHash(string field)
    {
        var original = AuditHash.Compute(AuditHash.Genesis, Entry());
        var entry = Entry();
        var previous = AuditHash.Genesis;

        switch (field)
        {
            case "previous": previous = new string('1', 64); break;
            case "user": entry.UserId = null; break;
            case "action": entry.Action = "LOGIN_FAILED"; break;
            case "entityType": entry.EntityType = "Card"; break;
            case "entityId": entry.EntityId = "x"; break;
            case "details": entry.Details = ""; break;
            default: entry.OccurredAt = entry.OccurredAt.AddTicks(10); break;
        }

        Assert.NotEqual(original, AuditHash.Compute(previous, entry));
    }

    [Fact]
    public void Compute_FieldBoundariesCannotBeShifted()
    {
        var a = Entry();
        a.EntityType = "Us";
        a.EntityId = "er1";
        var b = Entry();
        b.EntityType = "User";
        b.EntityId = "1";

        Assert.NotEqual(AuditHash.Compute(AuditHash.Genesis, a), AuditHash.Compute(AuditHash.Genesis, b));
    }

    [Fact]
    public void ToStoredPrecision_DropsSubMicrosecondTicksAndUsesUtc()
    {
        var time = new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.FromHours(2)).AddTicks(1_234_567);

        var stored = AuditHash.ToStoredPrecision(time);

        Assert.Equal(TimeSpan.Zero, stored.Offset);
        Assert.Equal(0, stored.Ticks % 10);
        Assert.Equal(time.UtcDateTime.AddTicks(-7), stored.UtcDateTime);
    }
}
