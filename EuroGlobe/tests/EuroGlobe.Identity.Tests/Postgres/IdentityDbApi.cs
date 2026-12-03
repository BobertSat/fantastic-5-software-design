using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>The real API on a fresh PostgreSQL database, with a recording audit log.</summary>
internal sealed class IdentityDbApi(string connectionString, params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public RecordingAuditLog Audit { get; } = new();

    public RecordingEventBus Events { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        builder.UseSetting("Identity:Jwt:SigningKey", "");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAuditLog>(Audit);
            services.AddSingleton<IEventBus>(Events);
        });
    }

    public Task<HttpResponseMessage> RegisterAsync(RegisterRequest request) =>
        CreateClient().PostAsJsonAsync("/api/users/register", request, Json);

    public Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password }, Json);

    public async Task<LoginResult> RegisterAndLoginAsync(RegisterRequest request)
    {
        (await RegisterAsync(request)).EnsureSuccessStatusCode();
        var login = await LoginAsync(request.Email!, request.Password!);
        login.EnsureSuccessStatusCode();
        return (await login.Content.ReadFromJsonAsync<LoginResult>(Json))!;
    }

    public Task<HttpResponseMessage> LoginAsync(string email, string password, string? totpCode) =>
        CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password, TotpCode = totpCode }, Json);

    public HttpClient ClientWithToken(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<T> WithDbAsync<T>(Func<IdentityDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IdentityDbContext>());
    }
}
