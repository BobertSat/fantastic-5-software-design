using System.Net.Http.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Persistence;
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

    /// <summary>False: keep the app's own clock (e.g. the simulated clock with Jobs:UseSimulatedClock).</summary>
    public bool UseFakeClock { get; init; } = true;

    public FakeScaService Sca { get; } = new();

    public FailingCommitInterceptor Commits { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        builder.UseSetting("Demo:EnableAdminEndpoints", "true");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAccountService>(Accounts);
            services.AddSingleton<IAuditLog>(Audit);
            services.AddSingleton<IKycStatusService>(Kyc);
            services.AddScoped<ICurrentUser, HeaderCurrentUser>();
            if (UseFakeClock)
            {
                services.AddSingleton<IClock>(Clock);
            }

            services.AddSingleton<IScaService>(Sca);
            services.AddSingleton<IMortgagesDbInterceptor>(Commits);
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

    /// <summary>Applies with the SCR-06 example for <paramref name="userId"/> (new account) and returns the mortgage id.</summary>
    public async Task<(Guid MortgageId, Guid AccountId)> ApprovedMortgageAsync(Guid userId)
    {
        var account = Accounts.AddAccount(userId);
        var response = await ApplyAsync(userId, ValidApplication(account));
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return (body.GetProperty("id").GetGuid(), account);
    }

    public async Task<HttpResponseMessage> DecideRateAsync(Guid userId, Guid mortgageId, string rateType) =>
        await ClientFor(userId).PostAsJsonAsync($"/api/mortgages/{mortgageId}/rate-decision", new { rateType });

    public async Task<HttpResponseMessage> SignAsync(Guid userId, Guid mortgageId, string? totpCode = FakeScaService.ValidCode) =>
        await ClientFor(userId).PostAsJsonAsync($"/api/mortgages/{mortgageId}/sign", new { totpCode });

    /// <summary>Applies, chooses <paramref name="rateType"/> and signs: an Active mortgage with its schedule.</summary>
    public async Task<(Guid MortgageId, Guid AccountId)> ActiveMortgageAsync(Guid userId, string rateType = "Fixed")
    {
        var (mortgageId, accountId) = await ApprovedMortgageAsync(userId);
        (await DecideRateAsync(userId, mortgageId, rateType)).EnsureSuccessStatusCode();
        (await SignAsync(userId, mortgageId)).EnsureSuccessStatusCode();
        return (mortgageId, accountId);
    }

    /// <summary>Direct database access for test setup (e.g. marking installments paid before Phase 9 exists).</summary>
    public async Task WithDbAsync(Func<MortgagesDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MortgagesDbContext>();
        await action(db);
        await db.SaveChangesAsync();
    }

    /// <summary>Runs the daily repayment job now, through the jobs admin endpoint (needs Database:MigrateOnStartup=true for the jobs tables).</summary>
    public async Task<System.Text.Json.JsonElement> RunRepaymentJobAsync()
    {
        var response = await CreateClient().PostAsync("/api/admin/jobs/mortgage-repayments/run", null);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
    }

    public async Task<HttpResponseMessage> PayDueAsync(Guid userId, Guid mortgageId) =>
        await ClientFor(userId).PostAsync($"/api/mortgages/{mortgageId}/payments", null);

    public async Task<System.Text.Json.JsonElement> DetailsAsync(Guid userId, Guid mortgageId) =>
        await ClientFor(userId).GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/mortgages/{mortgageId}");

    public async Task<List<System.Text.Json.JsonElement>> ScheduleAsync(Guid userId, Guid mortgageId) =>
        (await ClientFor(userId).GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/mortgages/{mortgageId}/schedule")).EnumerateArray().ToList();

    public async Task<HttpResponseMessage> PreviewEarlyRepaymentAsync(Guid userId, Guid mortgageId, string amount) =>
        await ClientFor(userId).GetAsync($"/api/mortgages/{mortgageId}/amortize/preview?amount={amount}");

    public async Task<HttpResponseMessage> RepayEarlyAsync(Guid userId, Guid mortgageId, decimal? amount, string? mode, string? totpCode = FakeScaService.ValidCode) =>
        await ClientFor(userId).PostAsJsonAsync($"/api/mortgages/{mortgageId}/amortize", new { amount, mode, totpCode });
}
