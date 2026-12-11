namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// Finds users for other modules, e.g. a shared-vault invitation by e-mail (SCR-16 "Member 2: laura.m@euroglobe.lt")
/// while the vault itself keeps user ids (spec §9.3). Implemented by the Identity module (ADR-S008). There is no
/// public API for it, so nobody can test which e-mails have an account.
/// </summary>
public interface IUserDirectory
{
    /// <summary>
    /// The verified user with this e-mail (case and surrounding spaces don't matter), or <c>null</c>. Unknown, Pending
    /// and Rejected users all give <c>null</c>, so nobody can be invited before onboarding is finished; callers
    /// shouldn't tell the user which of these it was.
    /// </summary>
    Task<DirectoryUser?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// The names to show for these users, as on SCR-16 ("Member 1 (Admin): Jonas K."): the first name and the last
    /// name's initial. Ids that aren't a user are left out.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);
}

/// <param name="DisplayName">"Jonas K.": the short form, so a lookup by e-mail doesn't reveal the full name.</param>
public sealed record DirectoryUser(Guid UserId, string DisplayName);
