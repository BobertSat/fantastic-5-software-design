using System.Security.Cryptography;

namespace EuroGlobe.Identity.Cards;

/// <summary>Card numbers: 16 digits with a Luhn check digit (ISO/IEC 7812), on a fictional EuroGlobe BIN.</summary>
internal static class CardNumber
{
    /// <summary>Fictional issuer prefix; the numbers can't belong to a real card scheme's customer.</summary>
    public const string Bin = "489637";

    public const int Length = 16;

    public static string Generate()
    {
        var digits = Bin + string.Concat(Enumerable.Range(0, Length - Bin.Length - 1).Select(_ => RandomNumberGenerator.GetInt32(10)));
        return digits + CheckDigit(digits);
    }

    public static bool IsValid(string number) =>
        number.Length == Length && number.All(char.IsAsciiDigit) && number[^1] - '0' == CheckDigit(number[..^1]);

    public static string Mask(string number) => "****" + number[^4..];

    /// <summary>Luhn: double every second digit from the right of the payload, sum the digits, round up to 10.</summary>
    private static int CheckDigit(string payload)
    {
        var sum = 0;
        for (var i = 0; i < payload.Length; i++)
        {
            var digit = payload[payload.Length - 1 - i] - '0';
            if (i % 2 == 0)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
        }

        return (10 - sum % 10) % 10;
    }
}

/// <summary>PIN and limit rules (ADR-S006).</summary>
internal static class CardRules
{
    public const decimal DefaultDailyLimit = 1_500m; // SCR-21 "Limit: EUR 1,500/day"
    public const decimal MaxDailyLimit = 10_000m;
    public const int ValidityYears = 3;

    /// <summary>The Lithuanian calendar day: the daily limit resets at midnight in Vilnius, not UTC.</summary>
    private static readonly TimeZoneInfo Vilnius = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vilnius");

    public static DateOnly LimitDay(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Vilnius).DateTime);

    /// <summary>Valid until the end of the month, three years after issuance.</summary>
    public static DateOnly ExpiryFor(DateOnly issued)
    {
        var month = issued.AddYears(ValidityYears);
        return new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
    }

    public static bool IsValidLimit(decimal limit) => limit is > 0 and <= MaxDailyLimit && decimal.Round(limit, 2) == limit;

    /// <summary>Four digits, not all the same and not a straight run like 1234 or 9876.</summary>
    public static bool IsAcceptablePin(string? pin)
    {
        if (pin is not { Length: 4 } || !pin.All(char.IsAsciiDigit))
        {
            return false;
        }

        var steps = pin.Zip(pin.Skip(1), (a, b) => b - a).Distinct().ToList();
        return steps is not [0] and not [1] and not [-1];
    }
}
