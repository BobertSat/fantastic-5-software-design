using System.Globalization;

namespace EuroGlobe.Identity.Domain;

/// <summary>
/// Lithuanian personal code (asmens kodas): <c>G YYMMDD NNN K</c>. Table 8.1 (SCR-01A): "Validates LT ID
/// checksum". G is 1-6 (century and sex), YYMMDD a real birth date, K the checksum.
/// </summary>
internal static class LithuanianPersonalCode
{
    private static readonly int[] FirstWeights = [1, 2, 3, 4, 5, 6, 7, 8, 9, 1];
    private static readonly int[] SecondWeights = [3, 4, 5, 6, 7, 8, 9, 1, 2, 3];

    public static bool IsValid(string? code)
    {
        if (code is not { Length: 11 } || !code.All(char.IsAsciiDigit))
        {
            return false;
        }

        var digits = code.Select(c => c - '0').ToArray();
        if (digits[0] is < 1 or > 6)
        {
            return false;
        }

        var century = 1800 + (digits[0] - 1) / 2 * 100;
        var date = $"{century + digits[1] * 10 + digits[2]:D4}{code[3..7]}";
        if (!DateOnly.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return false;
        }

        return digits[10] == Checksum(digits);
    }

    private static int Checksum(int[] digits)
    {
        var first = WeightedSum(digits, FirstWeights) % 11;
        if (first != 10)
        {
            return first;
        }

        var second = WeightedSum(digits, SecondWeights) % 11;
        return second == 10 ? 0 : second;
    }

    private static int WeightedSum(int[] digits, int[] weights) => weights.Select((w, i) => w * digits[i]).Sum();
}
