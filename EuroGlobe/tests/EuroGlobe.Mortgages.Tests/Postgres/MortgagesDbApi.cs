using System.Net.Http.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Tests.Api;
using EuroGlobe.Mortgages.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>
/// The real API on a fresh PostgreSQL database, with fakes for the services other members own
/// (accounts, audit) and for KYC and the clock.
/// </summary>
internal sealed class MortgagesDbApi(string connectionString, params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public static readonly DateTimeOffset Start = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    public FakeAccountService Accounts { get; } = new();

    public RecordingAuditLog Audit { get; } = new();

    public SwitchableKycGate Kyc { get; } = new();

    public FakeClock Clock { get; } = new(Start);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAccountService>(Accounts);
            services.AddSingleton<IAuditLog>(Audit);
            services.AddSingleton<IMortgageKycGate>(Kyc);
            services.AddSingleton<IClock>(Clock);
        });
    }

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(MortgagesApi.UserHeader, userId.ToString());
        return client;
    }

    /// <summary>The SCR-06 example: €250,000 property, €50,000 down, 25 years, €4,800 income, €250 debts.</summary>
    public static Dictionary<string, object?> ValidApplication(Guid accountId) => new()
    {
        ["propertyValue"] = 250_000m,
        ["downPayment"] = 50_000m,
        ["amount"] = 200_000m,
        ["termMonths"] = 300,
        ["purpose"] = "Primary",
        ["netMonthlyIncome"] = 4_800m,
        ["existingMonthlyDebt"] = 250m,
        ["accountId"] = accountId,
        ["incomeProofDocumentRef"] = "uploads/bank_statement.pdf",
        ["creditCheckConsent"] = true,
    };

    public async Task<HttpResponseMessage> ApplyAsync(Guid userId, Dictionary<string, object?> body) =>
        await ClientFor(userId).PostAsJsonAsync("/api/mortgages", body);
}
