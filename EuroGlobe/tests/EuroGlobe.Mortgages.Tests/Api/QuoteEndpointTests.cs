using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Mortgages.Tests.Api;

public sealed class QuoteEndpointTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Quote_DefaultRates_ReturnsBothOptionsAsCamelCaseJson()
    {
        await using var api = new MortgagesApi();

        var response = await api.ClientFor(User).PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(200_000m, json.GetProperty("amount").GetDecimal());
        var options = json.GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(["Fixed", "Variable"], options.Select(o => o.GetProperty("rateType").GetString()));
        Assert.Equal(1_017.41m, options[0].GetProperty("monthlyPayment").GetDecimal());
        Assert.Equal(305_222.16m, options[0].GetProperty("totalCost").GetDecimal());
        Assert.Equal(1_072.31m, options[1].GetProperty("monthlyPayment").GetDecimal());
        Assert.Equal(0.0275m, options[1].GetProperty("euribor").GetDecimal());
        Assert.Equal(121_692.17m, options[1].GetProperty("totalInterest").GetDecimal());
    }

    [Fact]
    public async Task Quote_ConfiguredRates_AreUsed()
    {
        await using var api = new MortgagesApi(("Mortgages:FixedAnnualRate", "0.0415"), ("Mortgages:DefaultEuribor", "0.0475"));

        var response = await api.ClientFor(User).PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 });

        var options = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(1_072.31m, options[0].GetProperty("monthlyPayment").GetDecimal());
        Assert.Equal(1_307.00m, options[1].GetProperty("monthlyPayment").GetDecimal());
    }

    [Fact]
    public async Task Quote_OutsideLimits_Returns400WithFieldErrors()
    {
        await using var api = new MortgagesApi();

        var response = await api.ClientFor(User).PostAsJsonAsync("/api/mortgages/quote", new { amount = 5_000, termMonths = 12 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await MortgagesApi.ReadProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("amount", out _));
        Assert.True(errors.TryGetProperty("termMonths", out _));
    }

    [Fact]
    public async Task Quote_NoUser_Returns401()
    {
        await using var api = new MortgagesApi();

        var response = await api.CreateClient().PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Quote_RealIdentityModule_IgnoresTheTestHeaderAndRequiresALogin()
    {
        // No test overrides: member 1's token-based ICurrentUser (ADR-S001), as in the running app.
        await using var factory = new WebApplicationFactory<Program>();
        await using var api = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:EuroGlobe", "");
            b.UseSetting("Jobs:SchedulerEnabled", "false");
            b.UseSetting("Identity:Jwt:SigningKey", "");
        });

        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(MortgagesApi.UserHeader, User.ToString());
        var response = await client.PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
    }
}
