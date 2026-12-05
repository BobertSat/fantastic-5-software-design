using Microsoft.Extensions.Options;

namespace EuroGlobe.Investments.MarketData;

// Section "Investments:MarketData" in appsettings.json. The defaults are the public endpoints (ADR-I005).
public sealed class MarketDataOptions
{
    public const string SectionName = "Investments:MarketData";

    // Public APIs refuse requests without one (Yahoo answers 429).
    public const string UserAgent = "EuroGlobe/1.0 (university project)";

    public string CoinGeckoBaseUrl { get; set; } = "https://api.coingecko.com/api/v3/";

    // Optional free "demo" key for higher CoinGecko rate limits; empty = no key. A secret: never put it in
    // appsettings.json. Set the environment variable Investments__MarketData__CoinGeckoApiKey (ADR-I005).
    // It is sent only as a header over HTTPS, and HttpClient logging redacts header values.
    public string CoinGeckoApiKey { get; set; } = "";

    public string YahooFinanceBaseUrl { get; set; } = "https://query1.finance.yahoo.com/";

    public string FrankfurterBaseUrl { get; set; } = "https://api.frankfurter.dev/v1/";
}

internal sealed class MarketDataOptionsValidator : IValidateOptions<MarketDataOptions>
{
    public ValidateOptionsResult Validate(string? name, MarketDataOptions options)
    {
        var failures = new List<string>();

        Check(options.CoinGeckoBaseUrl, nameof(options.CoinGeckoBaseUrl), failures);
        Check(options.YahooFinanceBaseUrl, nameof(options.YahooFinanceBaseUrl), failures);
        Check(options.FrankfurterBaseUrl, nameof(options.FrankfurterBaseUrl), failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string url, string field, List<string> failures)
    {
        // HTTPS only: the API key and the prices must not travel in plain text or be changed on the way.
        var valid = Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && url.EndsWith('/');

        if (!valid)
        {
            failures.Add($"{SectionNameFor(field)} must be an absolute https URL ending with '/'.");
        }
    }

    private static string SectionNameFor(string field) => $"{MarketDataOptions.SectionName}:{field}";
}
