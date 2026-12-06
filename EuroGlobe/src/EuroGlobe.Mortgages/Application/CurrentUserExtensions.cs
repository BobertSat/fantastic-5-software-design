using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Application;

/// <summary>Member 1's shared <see cref="ICurrentUser"/> (ADR-S001), with the mortgage module's 401 (ADR-M018).</summary>
public static class CurrentUserExtensions
{
    /// <exception cref="MortgageUnauthenticatedException">No user is signed in.</exception>
    public static Guid RequireUserId(this ICurrentUser currentUser) =>
        currentUser.UserId ?? throw new MortgageUnauthenticatedException();
}
