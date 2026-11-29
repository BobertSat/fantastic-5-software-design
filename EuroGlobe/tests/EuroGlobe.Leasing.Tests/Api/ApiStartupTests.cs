using System.Net;
using System.Text.Json;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Leasing.Tests.Api;

/// <summary>The real API (<c>Program</c>) starts with the leasing module registered.</summary>
public sealed class ApiStartupTests
{
    [Fact]
    public async Task Api_WithLeasingModule_StartsAndServesRequests()
    {
        await using var api = new ApiFactory();

        var response = await api.CreateClient().GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(api.Services.GetRequiredService<LeasingOptions>());
    }

    [Fact]
    public async Task Api_WithoutDatabase_LeasingDbContextExplainsWhatIsMissing()
    {
        await using var api = new ApiFactory();
        using var scope = api.Services.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<LeasingDbContext>());

        Assert.Contains("ConnectionStrings:EuroGlobe", ex.Message);
    }

    [Theory]
    [InlineData(LeasingState.Draft, "\"Draft\"")]
    [InlineData(LeasingState.Active, "\"Active\"")]
    [InlineData(LeasingState.Rejected, "\"Rejected\"")]
    [InlineData(LeasingState.Closed, "\"Closed\"")]
    public async Task LeasingState_SerializesAsName_WithApiJsonOptions(LeasingState state, string json)
    {
        await using var api = new ApiFactory();
        var options = api.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

        Assert.Equal(json, JsonSerializer.Serialize(state, options));
    }
}
