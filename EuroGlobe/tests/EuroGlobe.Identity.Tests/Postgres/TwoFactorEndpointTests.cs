using System.Net;
using System.Net.Http.Json;
using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>SCR-02 2FA setup, login with a code and the shared SCA check, through HTTP on PostgreSQL (ADR-S004).</summary>
[Collection(PostgresCollection.Name)]
public sealed class TwoFactorEndpointTests(PostgresFixture postgres)
{
    private async Task<IdentityDbApi> ApiAsync(params (string Key, string Value)[] settings) =>
        new(await postgres.CreateDatabaseAsync(), settings);

    private static async Task<string?> CodeOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Extensions["code"]?.ToString();

    private static long CurrentStep => IdentityDbApi.CurrentStep;

    private static string CodeAt(string setupKey, long step) => IdentityDbApi.CodeAt(setupKey, step);

    private static async Task<TwoFactorSetup> BeginSetupAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/auth/2fa/setup", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TwoFactorSetup>(IdentityDbApi.Json))!;
    }

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient client, string? code) =>
        client.PostAsJsonAsync("/api/auth/2fa/confirm", new ConfirmTwoFactorRequest { Code = code }, IdentityDbApi.Json);

    private static Task<(HttpClient Client, Guid UserId, string SetupKey, long UsedStep)> OnboardAsync(IdentityDbApi api, RegisterRequest request) =>
        api.OnboardAsync(request);

    [Fact]
    public async Task Setup_ReturnsASetupKeyAndQrLinkForTheUser()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local(email: "jonas@example.com"));

        var setup = await BeginSetupAsync(api.ClientWithToken(login.Token));

        Assert.Matches("^([A-Z2-7]{4}-){7}[A-Z2-7]{4}$", setup.SetupKey); // 160 bits = 32 Base32 characters
        Assert.StartsWith("otpauth://totp/EuroGlobe:jonas%40example.com?secret=" + setup.SetupKey.Replace("-", ""), setup.OtpAuthUri);
    }

    [Fact]
    public async Task Confirm_CorrectCode_TurnsOn2faVerifiesThePendingUserAndPublishesUserVerified()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        var client = api.ClientWithToken(login.Token);
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument);
        var setup = await BeginSetupAsync(client);

        var response = await ConfirmAsync(client, CodeAt(setup.SetupKey, CurrentStep));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = (await response.Content.ReadFromJsonAsync<TwoFactorStatus>(IdentityDbApi.Json))!;
        Assert.True(status.TwoFactorEnabled);
        Assert.Equal(KycStatus.Verified, status.KycStatus);

        var verified = Assert.IsType<UserVerified>(Assert.Single(api.Events.Events));
        Assert.Equal(login.UserId, verified.UserId);
        Assert.Contains(api.Audit.Entries, e => e.Action == TwoFactorService.KycVerifiedAuditAction);
        Assert.Contains(api.Audit.Entries, e => e.Action == TwoFactorService.EnabledAuditAction);

        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<IKycStatusService>().IsVerifiedAsync(login.UserId));
    }

    [Fact]
    public async Task Confirm_RejectedUser_Enables2faButStaysRejected()
    {
        await using var api = await ApiAsync(("Identity:Kyc:SanctionedNames:0", "Jonas Kazlauskas"));
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        var client = api.ClientWithToken(login.Token);
        var setup = await BeginSetupAsync(client);

        var status = await (await ConfirmAsync(client, CodeAt(setup.SetupKey, CurrentStep))).Content.ReadFromJsonAsync<TwoFactorStatus>(IdentityDbApi.Json);

        Assert.Equal(KycStatus.Rejected, status!.KycStatus);
        Assert.Empty(api.Events.Events);
    }

    [Fact]
    public async Task Confirm_PendingUserWithoutDocuments_Returns422_KeepsPending_AndTheCodeStillWorksAfterUploading()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        var client = api.ClientWithToken(login.Token);
        var setup = await BeginSetupAsync(client);
        var code = CodeAt(setup.SetupKey, CurrentStep);

        var refused = await ConfirmAsync(client, code); // e.g. /setup-2fa opened directly, skipping the upload step

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("KYC_DOCUMENTS_MISSING", await CodeOf(refused));
        var user = await api.WithDbAsync(db => db.Users.SingleAsync());
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(KycStatus.Pending, user.KycStatus);
        Assert.Empty(api.Events.Events); // no UserVerified, so no primary account is opened

        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument);
        var accepted = await ConfirmAsync(client, code); // checked before the code, so the code wasn't used up

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(KycStatus.Verified, (await accepted.Content.ReadFromJsonAsync<TwoFactorStatus>(IdentityDbApi.Json))!.KycStatus);
    }

    [Fact]
    public async Task Confirm_BusinessUser_NeedsTheRegistryExtract_NotAnIdentityDocument()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Business());
        var client = api.ClientWithToken(login.Token);
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument);
        var setup = await BeginSetupAsync(client);

        var refused = await ConfirmAsync(client, CodeAt(setup.SetupKey, CurrentStep));
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.RegistryExtract);
        var accepted = await ConfirmAsync(client, CodeAt(setup.SetupKey, CurrentStep));

        Assert.Equal("KYC_DOCUMENTS_MISSING", await CodeOf(refused));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Confirm_ForeignUser_ErasmusProofIsOptional()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Foreign());
        var client = api.ClientWithToken(login.Token);
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument); // passport scan only
        var setup = await BeginSetupAsync(client);

        var response = await ConfirmAsync(client, CodeAt(setup.SetupKey, CurrentStep));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Confirm_WrongCode_Returns422AndKeeps2faOff()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        var client = api.ClientWithToken(login.Token);
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument);
        var setup = await BeginSetupAsync(client);
        var wrong = CodeAt(setup.SetupKey, CurrentStep + 5);

        var response = await ConfirmAsync(client, wrong);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("INVALID_TWO_FACTOR_CODE", await CodeOf(response));
        Assert.False(await api.WithDbAsync(async db => (await db.Users.SingleAsync()).TwoFactorEnabled));
    }

    [Fact]
    public async Task Confirm_BeforeSetup_Returns409_AndSetupAgainAfterEnabling_Returns409()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local());
        var client = api.ClientWithToken(login.Token);

        var early = await ConfirmAsync(client, "123456");
        await IdentityDbApi.UploadDocumentAsync(client, KycDocumentKind.IdentityDocument);
        var setup = await BeginSetupAsync(client);
        var step = CurrentStep;
        await ConfirmAsync(client, CodeAt(setup.SetupKey, step));
        var again = await client.PostAsync("/api/auth/2fa/setup", null);
        var confirmAgain = await ConfirmAsync(client, CodeAt(setup.SetupKey, step + 1));

        Assert.Equal("TWO_FACTOR_SETUP_NOT_STARTED", await CodeOf(early));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("TWO_FACTOR_ALREADY_ENABLED", await CodeOf(confirmAgain));
    }

    [Fact]
    public async Task Setup_WithoutToken_Returns401()
    {
        await using var api = await ApiAsync();

        var setup = await api.CreateClient().PostAsync("/api/auth/2fa/setup", null);
        var confirm = await ConfirmAsync(api.CreateClient(), "123456");

        Assert.Equal("UNAUTHENTICATED", await CodeOf(setup));
        Assert.Equal(HttpStatusCode.Unauthorized, confirm.StatusCode);
    }

    [Fact]
    public async Task Login_With2faOn_NeedsAFreshCode()
    {
        await using var api = await ApiAsync();
        var request = TestSupport.Local();
        var (_, userId, setupKey, usedStep) = await OnboardAsync(api, request);

        var noCode = await api.LoginAsync(request.Email!, request.Password!);
        var reused = await api.LoginAsync(request.Email!, request.Password!, CodeAt(setupKey, usedStep)); // used by the confirm step
        var fresh = await api.LoginAsync(request.Email!, request.Password!, CodeAt(setupKey, usedStep + 1));

        Assert.Equal(HttpStatusCode.Unauthorized, noCode.StatusCode);
        Assert.Equal("TWO_FACTOR_REQUIRED", await CodeOf(noCode));
        Assert.Equal("INVALID_TWO_FACTOR_CODE", await CodeOf(reused));
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        var login = (await fresh.Content.ReadFromJsonAsync<LoginResult>(IdentityDbApi.Json))!;
        Assert.Equal(KycStatus.Verified, login.KycStatus);
        Assert.Contains(api.Audit.Entries, e => e.Action == AuthService.LoginFailedAuditAction && e.Details == "Wrong 2FA code" && e.UserId == userId);
    }

    [Fact]
    public async Task Login_WrongPasswordWith2faOn_StillSaysInvalidCredentials()
    {
        await using var api = await ApiAsync();
        var request = TestSupport.Local();
        var (_, _, setupKey, usedStep) = await OnboardAsync(api, request);

        var response = await api.LoginAsync(request.Email!, "wrong-password1", CodeAt(setupKey, usedStep + 1));

        Assert.Equal("INVALID_CREDENTIALS", await CodeOf(response));
    }

    [Fact]
    public async Task Profile_ShowsWhether2faIsOn()
    {
        await using var api = await ApiAsync();
        var (client, _, _, _) = await OnboardAsync(api, TestSupport.Local());

        var profile = await client.GetFromJsonAsync<UserProfile>("/api/users/me", IdentityDbApi.Json);

        Assert.True(profile!.TwoFactorEnabled);
        Assert.Equal(KycStatus.Verified, profile.KycStatus);
    }

    [Fact]
    public async Task ScaService_ForOtherModules_AcceptsAFreshCodeOnceAndRejectsEverythingElse()
    {
        await using var api = await ApiAsync();
        var (_, userId, setupKey, usedStep) = await OnboardAsync(api, TestSupport.Local());
        var withoutTwoFactor = await api.RegisterAndLoginAsync(TestSupport.Foreign());

        async Task<bool> VerifyAsync(Guid id, string code)
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IScaService>().VerifyTotpAsync(id, code);
        }

        Assert.False(await VerifyAsync(userId, "123456")); // the old mock accepted any 6 digits
        Assert.False(await VerifyAsync(userId, CodeAt(setupKey, usedStep))); // already used to confirm the setup
        Assert.True(await VerifyAsync(userId, CodeAt(setupKey, usedStep + 1)));
        Assert.False(await VerifyAsync(userId, CodeAt(setupKey, usedStep + 1))); // replay
        Assert.False(await VerifyAsync(withoutTwoFactor.UserId, "123456"));
        Assert.False(await VerifyAsync(Guid.NewGuid(), "123456"));
    }
}
