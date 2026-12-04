using System.Security.Cryptography;
using System.Text;

namespace EuroGlobe.Vaults.Domain;

// The same mod-97 rules as the accounts module's IbanGenerator, copied so the vaults module doesn't reference it.
public static class Iban
{
    public const int MaxLength = 34;
    private const string CountryCode = "LT";
    private const string BankCode = "99999";

    public static string Generate()
    {
        var bban = new StringBuilder(BankCode);
        for (var i = 0; i < 11; i++)
        {
            bban.Append(RandomNumberGenerator.GetInt32(10));
        }

        var check = 98 - Mod97(bban + CountryCode + "00");
        return $"{CountryCode}{check:D2}{bban}";
    }

    public static string Normalize(string iban) => iban.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();

    public static bool IsValid(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban))
        {
            return false;
        }

        var s = Normalize(iban);
        if (s.Length < 15 || s.Length > MaxLength || !s.All(char.IsAsciiLetterOrDigit)
            || !char.IsAsciiLetter(s[0]) || !char.IsAsciiLetter(s[1]))
        {
            return false;
        }

        return Mod97(s[4..] + s[..4]) == 1;
    }

    private static int Mod97(string s)
    {
        var rem = 0;
        foreach (var c in s)
        {
            rem = char.IsAsciiDigit(c)
                ? (rem * 10 + (c - '0')) % 97
                : (rem * 100 + (c - 'A' + 10)) % 97;
        }

        return rem;
    }
}
