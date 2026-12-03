using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Application;

/// <summary>Login and the signed-in user's profile (spec §9.2, §9.3).</summary>
public interface IAuthService
{
    /// <summary>Checks the email and password and returns a login token (ADR-S002).</summary>
    Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken cancellationToken);
}

internal sealed class AuthService(
    IdentityDbContext db,
    IPasswordHasher<User> passwordHasher,
    JwtTokenService tokens,
    IAuditLog audit) : IAuthService
{
    internal const string LoginSucceededAuditAction = "LOGIN_SUCCEEDED";
    internal const string LoginFailedAuditAction = "LOGIN_FAILED";

    // Hashed once, so an unknown email takes as long as a wrong password and doesn't reveal who is registered.
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString()));

    public async Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            throw new IdentityValidationException(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Email and password are required."],
            });
        }

        var email = User.NormalizeEmail(request.Email);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is null)
        {
            passwordHasher.VerifyHashedPassword(new User(), DummyHash.Value, request.Password);
            await audit.LogAsync(null, LoginFailedAuditAction, "User", "unknown", "Unknown email", cancellationToken);
            throw new InvalidCredentialsException();
        }

        var check = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (check == PasswordVerificationResult.Failed)
        {
            await audit.LogAsync(user.Id, LoginFailedAuditAction, "User", user.Id.ToString(), "Wrong password", cancellationToken);
            throw new InvalidCredentialsException();
        }

        if (check == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await db.SaveChangesAsync(cancellationToken);
        }

        var (token, expiresAt) = tokens.Issue(user.Id);
        await audit.LogAsync(user.Id, LoginSucceededAuditAction, "User", user.Id.ToString(), null, cancellationToken);

        return new LoginResult { Token = token, ExpiresAt = expiresAt, UserId = user.Id, KycStatus = user.KycStatus };
    }

    public async Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        // A valid token for a user that no longer exists is treated as not signed in.
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new IdentityUnauthenticatedException();

        return new UserProfile
        {
            Id = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            LegalType = user.LegalType,
            KycStatus = user.KycStatus,
            Country = user.Country,
            Phone = user.Phone,
            Address = user.Address,
            CreatedAt = user.CreatedAt,
        };
    }
}
