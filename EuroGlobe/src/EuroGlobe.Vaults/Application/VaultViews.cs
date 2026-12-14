using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Application;

// Members can be given by user id (spec §9.3) or by e-mail (SCR-16); e-mails are turned into ids through the Identity
// module's IUserDirectory (ADR-S008) and the vault keeps ids either way.
public sealed record CreateVaultRequest(
    string? Name, string? Currency, IReadOnlyList<Guid>? Members, int? Threshold, IReadOnlyList<string>? MemberEmails = null);

// DisplayName: SCR-16's "Jonas K." from the Identity module (ADR-S008); null when it can't be read.
public sealed record VaultMemberView(
    Guid UserId, VaultRole Role, MemberStatus Status, DateTimeOffset InvitedAt, DateTimeOffset? RespondedAt, string? DisplayName = null);

// Balances are null until the vault is Active, or when the account can't be read.
public sealed record VaultView(
    Guid Id,
    string Name,
    string Currency,
    VaultStatus Status,
    int Threshold,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? Iban,
    decimal? Balance,
    decimal? AvailableBalance,
    IReadOnlyList<VaultMemberView> Members);
