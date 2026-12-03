namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// Who is calling the API (ADR-S001). The Identity module implements it from the login token.
/// Modules use this instead of their own placeholders and map a missing user to 401 themselves.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The signed-in user's id, or <c>null</c> when nobody is signed in.</summary>
    Guid? UserId { get; }
}
