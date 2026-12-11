using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Application;

/// <summary>The shared <see cref="IUserDirectory"/> (ADR-S008), read from <c>identity.users</c>.</summary>
internal sealed class UserDirectory(IdentityDbContext db) : IUserDirectory
{
    public async Task<DirectoryUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        // Stored normalized at registration (RegistrationValidator), so this is an exact match on the unique index.
        var normalized = User.NormalizeEmail(email);
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Email == normalized && u.KycStatus == KycStatus.Verified)
            .Select(u => new { u.Id, u.FullName })
            .SingleOrDefaultAsync(cancellationToken);
        return user is null ? null : new DirectoryUser(user.Id, DisplayName(user.FullName));
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = userIds.Distinct().ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName })
            .ToListAsync(cancellationToken);
        return users.ToDictionary(u => u.Id, u => DisplayName(u.FullName));
    }

    /// <summary>"Jonas Kazlauskas" -> "Jonas K." (SCR-16); a single name stays as it is.</summary>
    internal static string DisplayName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => "",
            1 => parts[0],
            _ => $"{parts[0]} {char.ToUpperInvariant(parts[^1][0])}.",
        };
    }
}
