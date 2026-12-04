using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Application;

public sealed record CreateVaultRequest(string? Name, string? Currency, IReadOnlyList<Guid>? Members, int? Threshold);

public sealed record VaultMemberView(Guid UserId, VaultRole Role, MemberStatus Status, DateTimeOffset InvitedAt, DateTimeOffset? RespondedAt);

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

public sealed record DemoDepositView(Guid VaultId, decimal Balance, decimal AvailableBalance);
