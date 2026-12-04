using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>Register, login and profile through HTTP on a real PostgreSQL database (spec §9.2/§9.3, SCR-01A/B/C).</summary>
[Collection(PostgresCollection.Name)]
public sealed class IdentityEndpointTests(PostgresFixture postgres)
{
    private async Task<IdentityDbApi> ApiAsync(params (string Key, string Value)[] settings) =>
        new(await postgres.CreateDatabaseAsync(), settings);

    private static async Task<string?> CodeOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Extensions["code"]?.ToString();

    public static TheoryData<string> Tracks => ["local", "foreign", "business"];

    private static RegisterRequest Track(string track) => track switch
    {
        "local" => TestSupport.Local(),
        "foreign" => TestSupport.Foreign(),
        _ => TestSupport.Business(),
    };

    [Theory]
    [MemberData(nameof(Tracks))]
    public async Task Register_EachTrack_Returns201PendingAndStoresUserAndKycRecord(string track)
    {
        await using var api = await ApiAsync();
        var request = Track(track);

        var response = await api.RegisterAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<RegistrationResult>(IdentityDbApi.Json))!;
        Assert.Equal(KycStatus.Pending, result.KycStatus);
        Assert.Empty(result.RejectionReasons);

        var (user, record) = await api.WithDbAsync(async db =>
            (await db.Users.SingleAsync(), await db.KycRecords.SingleAsync()));
        Assert.Equal(result.UserId, user.Id);
        Assert.Equal(request.LegalType, user.LegalType);
        Assert.Equal(result.UserId, record.UserId);
        Assert.True(record.Passed);
        Assert.NotEqual(request.Password, user.PasswordHash);
        Assert.Contains(api.Audit.Entries, e => e.Action == RegistrationService.RegisteredAuditAction && e.UserId == user.Id);
    }

    [Fact]
    public async Task Register_Business_StoresCompanyDetailsAsJson()
    {
        await using var api = await ApiAsync();

        await api.RegisterAsync(TestSupport.Business());

        var details = await api.WithDbAsync(async db => (await db.KycRecords.SingleAsync()).Details);
        using var json = JsonDocument.Parse(details);
        Assert.Equal("305891234", json.RootElement.GetProperty("registrationCode").GetString());
        Assert.Equal("Baltic FinTech Solutions UAB", json.RootElement.GetProperty("companyName").GetString());
    }

    [Fact]
    public async Task Register_KycCheckFails_Returns201RejectedWithReasonsAndAudits()
    {
        await using var api = await ApiAsync(("Identity:Kyc:RejectedDocumentNumbers:0", "AB123456"));

        var response = await api.RegisterAsync(TestSupport.Local());

        var result = (await response.Content.ReadFromJsonAsync<RegistrationResult>(IdentityDbApi.Json))!;
        Assert.Equal(KycStatus.Rejected, result.KycStatus);
        Assert.Equal(["DOCUMENT_NOT_VERIFIED"], result.RejectionReasons);
        Assert.Contains(api.Audit.Entries, e => e.Action == RegistrationService.KycRejectedAuditAction);
    }

    [Fact]
    public async Task Register_SameEmailInAnyCase_Returns409()
    {
        await using var api = await ApiAsync();
        await api.RegisterAsync(TestSupport.Local(email: "jonas@example.com"));

        var response = await api.RegisterAsync(TestSupport.Foreign(email: "JONAS@Example.com"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EMAIL_TAKEN", await CodeOf(response));
    }

    [Fact]
    public async Task Register_SameEmailAtTheSameTime_OnlyOneSucceeds()
    {
        await using var api = await ApiAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => api.RegisterAsync(TestSupport.Local())));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Fact]
    public async Task Register_InvalidForm_Returns400WithFieldErrors()
    {
        await using var api = await ApiAsync();

        var response = await api.RegisterAsync(TestSupport.Local(personalCode: "39405120000"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        Assert.Equal("VALIDATION_FAILED", problem.Extensions["code"]?.ToString());
        Assert.Contains("local.personalCode", problem.Errors.Keys);
    }

    [Fact]
    public async Task Login_CorrectPassword_ReturnsATokenThatOpensTheProfile()
    {
        await using var api = await ApiAsync();

        var login = await api.RegisterAndLoginAsync(TestSupport.Local(email: "Jonas@Example.com"));
        var profile = await api.ClientWithToken(login.Token).GetFromJsonAsync<UserProfile>("/api/users/me", IdentityDbApi.Json);

        Assert.Equal(KycStatus.Pending, login.KycStatus);
        Assert.True(login.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(59));
        Assert.Equal(login.UserId, profile!.Id);
        Assert.Equal("jonas@example.com", profile.Email);
        Assert.Equal(LegalType.Local, profile.LegalType);
        Assert.Contains(api.Audit.Entries, e => e.Action == AuthService.LoginSucceededAuditAction && e.UserId == login.UserId);
    }

    [Fact]
    public async Task Login_WrongPasswordOrUnknownEmail_GivesTheSame401()
    {
        await using var api = await ApiAsync();
        await api.RegisterAsync(TestSupport.Local());

        var wrongPassword = await api.LoginAsync("jonas@example.com", "wrong-password1");
        var unknownEmail = await api.LoginAsync("nobody@example.com", "secret123");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal("INVALID_CREDENTIALS", await CodeOf(wrongPassword));
        Assert.Equal("INVALID_CREDENTIALS", await CodeOf(unknownEmail));
        Assert.Equal(2, api.Audit.Entries.Count(e => e.Action == AuthService.LoginFailedAuditAction));
    }

    [Fact]
    public async Task Login_MissingFields_Returns400()
    {
        await using var api = await ApiAsync();

        var response = await api.LoginAsync(" ", "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_FAILED", await CodeOf(response));
    }

    [Fact]
    public async Task Me_WithoutTokenOrWithTamperedToken_Returns401()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());

        var noToken = await api.CreateClient().GetAsync("/api/users/me");
        var tampered = await api.ClientWithToken(login.Token[..^2] + "xx").GetAsync("/api/users/me");

        Assert.Equal("UNAUTHENTICATED", await CodeOf(noToken));
        Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);
    }

    [Fact]
    public async Task Me_TokenOfADeletedUser_Returns401()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        await api.WithDbAsync(db => db.Users.ExecuteDeleteAsync());

        var response = await api.ClientWithToken(login.Token).GetAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_OldPasswordHashFormat_IsUpgradedOnLogin()
    {
        await using var api = await ApiAsync();
        var request = TestSupport.Local();
        await api.RegisterAsync(request);
        // An ASP.NET Core Identity V2 hash (PBKDF2-SHA1) that the default hasher accepts but wants to rehash.
        var v2Hash = new Microsoft.AspNetCore.Identity.PasswordHasher<User>(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.AspNetCore.Identity.PasswordHasherOptions
            {
                CompatibilityMode = Microsoft.AspNetCore.Identity.PasswordHasherCompatibilityMode.IdentityV2,
            })).HashPassword(new User(), request.Password!);
        await api.WithDbAsync(db => db.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, v2Hash)));

        (await api.LoginAsync(request.Email!, request.Password!)).EnsureSuccessStatusCode();

        var stored = await api.WithDbAsync(async db => (await db.Users.SingleAsync()).PasswordHash);
        Assert.NotEqual(v2Hash, stored);
        (await api.LoginAsync(request.Email!, request.Password!)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task SharedContracts_KycStatusAndCurrentUser_ReadFromTheModule()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var kyc = scope.ServiceProvider.GetRequiredService<IKycStatusService>();
            Assert.False(await kyc.IsVerifiedAsync(login.UserId)); // Pending until 2FA setup (ADR-S003)
            Assert.False(await kyc.IsVerifiedAsync(Guid.NewGuid()));
        }

        await api.WithDbAsync(db => db.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KycStatus, KycStatus.Verified)));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IKycStatusService>().IsVerifiedAsync(login.UserId));
        }
    }
}
