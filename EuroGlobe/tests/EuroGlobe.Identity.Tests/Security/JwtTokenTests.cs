using System.Security.Claims;
using EuroGlobe.Identity.Security;
using EuroGlobe.Identity.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EuroGlobe.Identity.Tests.Security;

public sealed class JwtTokenTests
{
    private const string Key = "a-test-signing-key-that-is-long-enough!";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 30, TimeSpan.Zero);

    private static (JwtTokenService Tokens, JwtSigningKey SigningKey, JwtSettings Settings) Create(
        string signingKey = Key, string environment = "Development", TimeProvider? time = null)
    {
        var options = Options.Create(new IdentityModuleOptions { Jwt = new JwtSettings { SigningKey = signingKey, LifetimeMinutes = 60 } });
        var key = new JwtSigningKey(options, TestSupport.Environment(environment), NullLogger<JwtSigningKey>.Instance);
        return (new JwtTokenService(key, options, time ?? new FakeTimeProvider(Now)), key, options.Value.Jwt);
    }

    private static Task<TokenValidationResult> ValidateAsync(string token, JwtSettings settings, JwtSigningKey key) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, JwtTokenService.ValidationParameters(settings, key));

    [Fact]
    public async Task Issue_ThenValidate_GivesBackTheUserIdAsSub()
    {
        var (tokens, key, settings) = Create(time: TimeProvider.System);
        var userId = Guid.CreateVersion7();

        var (token, _) = tokens.Issue(userId);
        var result = await ValidateAsync(token, settings, key);

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal(userId.ToString(), result.ClaimsIdentity.Name);
        Assert.Equal("EuroGlobe", result.Issuer);
    }

    [Fact]
    public void Issue_ExpiresAfterTheLifetime_InWholeSeconds()
    {
        var (tokens, _, _) = Create();

        var (token, expiresAt) = tokens.Issue(Guid.CreateVersion7());

        Assert.Equal(new DateTimeOffset(2026, 12, 3, 13, 0, 30, TimeSpan.Zero), expiresAt);
        Assert.Equal(expiresAt.UtcDateTime, new JsonWebToken(token).ValidTo);
    }

    [Fact]
    public async Task Validate_ExpiredToken_Fails()
    {
        var (tokens, key, settings) = Create(time: new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-2)));

        var (token, _) = tokens.Issue(Guid.CreateVersion7());

        Assert.IsType<SecurityTokenExpiredException>((await ValidateAsync(token, settings, key)).Exception);
    }

    [Fact]
    public async Task Validate_TokenSignedWithAnotherKey_Fails()
    {
        var (tokens, _, settings) = Create(time: TimeProvider.System);
        var (_, otherKey, _) = Create(signingKey: "another-signing-key-that-is-long-enough");

        var (token, _) = tokens.Issue(Guid.CreateVersion7());

        Assert.False((await ValidateAsync(token, settings, otherKey)).IsValid);
    }

    [Fact]
    public async Task SigningKey_EmptyInDevelopment_IsRandomButStablePerAppStart()
    {
        var (tokens, key, settings) = Create(signingKey: "", time: TimeProvider.System);
        var (_, otherAppStart, _) = Create(signingKey: "");

        var (token, _) = tokens.Issue(Guid.CreateVersion7());

        Assert.True((await ValidateAsync(token, settings, key)).IsValid);
        Assert.False((await ValidateAsync(token, settings, otherAppStart)).IsValid);
    }

    [Fact]
    public void SigningKey_EmptyOutsideDevelopment_FailsOnFirstUseWithAClearMessage()
    {
        var (tokens, _, _) = Create(signingKey: "", environment: Environments.Production);

        var error = Assert.Throws<InvalidOperationException>(() => tokens.Issue(Guid.CreateVersion7()));

        Assert.Equal(JwtSigningKey.MissingKeyMessage, error.Message);
    }

    [Fact]
    public void SigningKey_ConfiguredInProduction_IsUsed()
    {
        var (tokens, _, _) = Create(environment: Environments.Production);

        Assert.NotEmpty(tokens.Issue(Guid.CreateVersion7()).Token);
    }

    [Theory]
    [InlineData("", "EuroGlobe", "", 60, 1)]
    [InlineData("EuroGlobe", "EuroGlobe", "too-short", 60, 1)]
    [InlineData("EuroGlobe", "EuroGlobe", "", 0, 1)]
    [InlineData("EuroGlobe", "EuroGlobe", "", 1441, 1)]
    [InlineData("EuroGlobe", "EuroGlobe", Key, 1440, 0)]
    public void OptionsValidator_ChecksIssuerKeyLengthAndLifetime(string issuer, string audience, string key, int lifetime, int errors)
    {
        var options = new IdentityModuleOptions
        {
            Jwt = new JwtSettings { Issuer = issuer, Audience = audience, SigningKey = key, LifetimeMinutes = lifetime },
        };

        var result = new IdentityModuleOptionsValidator().Validate(null, options);

        Assert.Equal(errors, result.Failures?.Count() ?? 0);
    }

    [Fact]
    public void CurrentUser_ReadsSubOnlyFromAnAuthenticatedUser()
    {
        var userId = Guid.CreateVersion7();
        var sub = new Claim(JwtRegisteredClaimNames.Sub, userId.ToString());

        Assert.Equal(userId, CurrentUser(new ClaimsIdentity([sub], "Bearer")));
        Assert.Null(CurrentUser(new ClaimsIdentity([sub]))); // not authenticated
        Assert.Null(CurrentUser(new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, "not-a-guid")], "Bearer")));
        Assert.Null(new HttpCurrentUser(new HttpContextAccessor()).UserId); // no request
    }

    private static Guid? CurrentUser(ClaimsIdentity identity)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
        return new HttpCurrentUser(accessor).UserId;
    }
}
