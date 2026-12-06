using System.Text.Json;

namespace EuroGlobe.Mortgages.Tests.Api;

/// <summary>
/// The mortgage part of <c>/openapi/v1.json</c> is complete enough to use without reading the code (Phase 11):
/// every operation is described, every error is documented as RFC 7807 problem JSON (ADR-M018), and the request
/// bodies carry examples.
/// </summary>
public sealed class OpenApiDocumentTests : IAsyncLifetime
{
    private readonly MortgagesApi _api = new(("Demo:EnableAdminEndpoints", "true"));
    private JsonElement _document;

    public async Task InitializeAsync() =>
        _document = JsonDocument.Parse(await _api.CreateClient().GetStringAsync("/openapi/v1.json")).RootElement;

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private IEnumerable<(string Path, string Method, JsonElement Operation)> MortgageOperations() =>
        _document.GetProperty("paths").EnumerateObject()
            .Where(p => p.Name.StartsWith("/api/mortgages", StringComparison.Ordinal)
                || p.Name.StartsWith("/api/admin/mortgages", StringComparison.Ordinal)
                || p.Name.StartsWith("/api/admin/euribor", StringComparison.Ordinal))
            .SelectMany(p => p.Value.EnumerateObject().Select(o => (p.Name, o.Name, o.Value)));

    [Fact]
    public void Document_ListsEveryMortgageEndpoint()
    {
        var operations = MortgageOperations().Select(o => $"{o.Method.ToUpperInvariant()} {o.Path}").ToHashSet();

        Assert.Equal(15, operations.Count);
        Assert.Contains("POST /api/mortgages/{id}/amortize", operations);
        Assert.Contains("GET /api/mortgages/{id}/amortize/preview", operations);
        Assert.Contains("PUT /api/admin/euribor", operations);
    }

    [Fact]
    public void EveryOperation_HasASummaryAndDescribedParameters()
    {
        foreach (var (path, method, operation) in MortgageOperations())
        {
            Assert.False(string.IsNullOrWhiteSpace(operation.TryGetProperty("summary", out var s) ? s.GetString() : null), $"{method} {path} has no summary");
            if (operation.TryGetProperty("parameters", out var parameters))
            {
                foreach (var parameter in parameters.EnumerateArray())
                {
                    Assert.True(parameter.TryGetProperty("description", out _), $"{method} {path}: parameter {parameter.GetProperty("name")} has no description");
                }
            }
        }
    }

    [Fact]
    public void EveryErrorResponse_IsProblemJson()
    {
        var errors = 0;
        foreach (var (path, method, operation) in MortgageOperations())
        {
            foreach (var response in operation.GetProperty("responses").EnumerateObject().Where(r => r.Name[0] is '4' or '5'))
            {
                var content = response.Value.GetProperty("content");
                Assert.Equal(["application/problem+json"], content.EnumerateObject().Select(c => c.Name));
                Assert.EndsWith("ProblemDetails", content.GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
                errors++;
            }
        }

        Assert.True(errors > 50, $"Only {errors} error responses are documented.");
    }

    [Theory]
    [InlineData("ApplyForMortgageRequest")]
    [InlineData("QuoteRequest")]
    [InlineData("RateDecisionRequest")]
    [InlineData("SignContractRequest")]
    [InlineData("EarlyRepaymentRequest")]
    [InlineData("SetEuriborRequest")]
    public void RequestBodies_HaveAnExampleForEveryField(string schema)
    {
        var properties = _document.GetProperty("components").GetProperty("schemas").GetProperty(schema).GetProperty("properties");

        foreach (var property in properties.EnumerateObject())
        {
            var hasExample = property.Value.TryGetProperty("examples", out _)
                || (property.Value.TryGetProperty("oneOf", out var oneOf) && oneOf.EnumerateArray().Any(o => o.TryGetProperty("examples", out _)));
            Assert.True(hasExample, $"{schema}.{property.Name} has no example");
        }
    }

    [Fact]
    public void TotpExample_IsAString()
    {
        var totp = _document.GetProperty("components").GetProperty("schemas").GetProperty("SignContractRequest")
            .GetProperty("properties").GetProperty("totpCode").GetProperty("examples")[0];

        Assert.Equal(("123456", JsonValueKind.String), (totp.GetString(), totp.ValueKind));
    }
}
