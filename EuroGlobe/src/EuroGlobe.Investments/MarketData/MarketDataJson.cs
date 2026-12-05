using System.Net.Http.Json;
using System.Text.Json;

namespace EuroGlobe.Investments.MarketData;

// Shared reading of the small JSON answers of the market data APIs.
internal static class MarketDataJson
{
    public static async Task<JsonElement> GetAsync(HttpClient http, string relativeUrl, string api, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(relativeUrl, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new MarketDataException($"{api} answered {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        try
        {
            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new MarketDataException($"{api} did not answer with JSON.", ex);
        }
    }

    // Follows the path of property names and returns the positive number at its end.
    public static decimal PositiveNumber(JsonElement root, string api, params string[] path)
    {
        var current = root;

        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                throw new MarketDataException($"{api} answer has no '{string.Join('.', path)}'.");
            }
        }

        if (current.ValueKind != JsonValueKind.Number || !current.TryGetDecimal(out var value) || value <= 0)
        {
            throw new MarketDataException($"{api} answer has no positive number at '{string.Join('.', path)}'.");
        }

        return value;
    }
}
