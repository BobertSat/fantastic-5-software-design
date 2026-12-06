using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Application;

internal static class CurrentUserExtensions
{
    // The shared current user comes from the login token (Identity module); nobody signed in is a 401 here.
    public static Guid RequireUserId(this ICurrentUser currentUser) =>
        currentUser.UserId ?? throw new VaultUnauthenticatedException();
}
