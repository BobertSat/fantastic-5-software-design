using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using EuroGlobe.Identity.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>The real API on a fresh PostgreSQL database, with a recording audit log, event bus and a settable clock.</summary>
internal sealed class IdentityDbApi(string connectionString, params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public RecordingAuditLog Audit { get; } = new();

    public RecordingEventBus Events { get; } = new();

    /// <summary>Business time (<see cref="IClock"/>). Login tokens and 2FA codes use the real clock.</summary>
    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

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
            services.AddSingleton<IClock>(Clock);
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

    public static long CurrentStep => Totp.StepAt(DateTimeOffset.UtcNow);

    /// <summary>
    /// The code an authenticator app shows in time step <paramref name="step"/>. Tests pin the step, so a 30-second
    /// boundary passing mid-test can't change which code is "already used" (the server accepts ±1 step).
    /// </summary>
    public static string CodeAt(string setupKey, long step) => Totp.Compute(Base32.Decode(setupKey.Replace("-", "")), step);

    /// <summary>A minimal file the upload accepts (detected as PDF from its first bytes).</summary>
    public static readonly byte[] Pdf = [.. "%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF"u8];

    /// <summary>Uploads one KYC document of <paramref name="kind"/> for the signed-in user (SCR-01A/B/C).</summary>
    public static async Task UploadDocumentAsync(HttpClient client, KycDocumentKind kind)
    {
        using var form = new MultipartFormDataContent { { new StringContent(kind.ToString()), "kind" } };
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "document.pdf");
        (await client.PostAsync("/api/users/me/documents", form)).EnsureSuccessStatusCode();
    }

    /// <summary>Uploads every document the user's registration track needs before 2FA can finish onboarding.</summary>
    public static async Task UploadRequiredDocumentsAsync(HttpClient client, LegalType legalType)
    {
        foreach (var kind in KycDocumentRequirements.RequiredFor(legalType))
        {
            await UploadDocumentAsync(client, kind);
        }
    }

    /// <summary>
    /// Registers, logs in, uploads the track's documents and finishes the 2FA setup, so the user is Verified. Returns
    /// a signed-in client, the user id, the setup key and the time step whose code was used.
    /// </summary>
    public async Task<(HttpClient Client, Guid UserId, string SetupKey, long UsedStep)> OnboardAsync(RegisterRequest request)
    {
        var login = await RegisterAndLoginAsync(request);
        var client = ClientWithToken(login.Token);
        await UploadRequiredDocumentsAsync(client, request.LegalType!.Value);
        var setupResponse = await client.PostAsync("/api/auth/2fa/setup", null);
        setupResponse.EnsureSuccessStatusCode();
        var setup = (await setupResponse.Content.ReadFromJsonAsync<TwoFactorSetup>(Json))!;
        var step = CurrentStep;
        (await client.PostAsJsonAsync("/api/auth/2fa/confirm", new ConfirmTwoFactorRequest { Code = CodeAt(setup.SetupKey, step) }, Json))
            .EnsureSuccessStatusCode();
        return (client, login.UserId, setup.SetupKey, step);
    }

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
