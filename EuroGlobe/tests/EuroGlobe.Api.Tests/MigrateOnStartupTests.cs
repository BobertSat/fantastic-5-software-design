using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Api.Tests;

// Database:MigrateOnStartup (docker-compose.local.yml) checks the connection string before it migrates (ADR-E001).
public class MigrateOnStartupTests
{
    [Fact]
    public void WithoutAConnectionString_TheApiDoesNotStart_AndSaysWhatToSet()
    {
        using var api = WithMigrateOnStartup("");

        var error = Assert.Throws<InvalidOperationException>(() => api.CreateClient());

        Assert.Contains("Set ConnectionStrings:EuroGlobe first", error.Message);
    }

    [Fact]
    public void TheSharedSupabaseDatabase_IsNeverMigratedOnStartup()
    {
        using var api = WithMigrateOnStartup(
            "Host=aws-1-eu-central-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.abc;Password=x");

        var error = Assert.Throws<InvalidOperationException>(() => api.CreateClient());

        Assert.Contains("not allowed on the shared Supabase database", error.Message);
    }

    private static WebApplicationFactory<Program> WithMigrateOnStartup(string connectionString) =>
        new ApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
        });
}
