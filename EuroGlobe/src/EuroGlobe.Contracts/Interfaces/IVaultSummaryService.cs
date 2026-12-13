namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// A user's shared vaults for SCR-05: the group balances and the "[ Shared Vaults ]" entry point (ADR-V007).
/// Implemented by the Vaults module, so the Dashboard never sees its database or domain types.
/// </summary>
public interface IVaultSummaryService
{
    /// <summary>
    /// Vaults where the user is an Active member, newest first. Vaults they were only invited to, or declined, are
    /// left out. Empty when the user has none.
    /// </summary>
    Task<IReadOnlyList<VaultSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One vault on SCR-05 ("Flat Vilnius Vault (GroupAccount #LT99..402): EUR 1,230.00"). Money is in EUR, the only
/// vault currency.
/// </summary>
/// <param name="Status"><c>Forming</c> (inviting members, no account yet) or <c>Active</c> (ADR-V001).</param>
/// <param name="Balance">The group account's balance; null while Forming or when the account can't be read.</param>
/// <param name="AvailableBalance">The balance minus money reserved for pending withdrawals; null like <paramref name="Balance"/>.</param>
/// <param name="PendingWithdrawals">Withdrawal requests still open: Pending and not yet past their expiry time.</param>
/// <param name="AwaitingMyVote">Those of them this user hasn't voted on (the requester has already approved their own).</param>
/// <param name="AccountId">The vault's group account, for the composite balance (ADR-A005); null while Forming.</param>
/// <param name="Iban">That account's IBAN; null while Forming.</param>
public sealed record VaultSummary(
    Guid VaultId,
    string Name,
    string Status,
    decimal? Balance,
    decimal? AvailableBalance,
    int PendingWithdrawals,
    int AwaitingMyVote,
    Guid? AccountId,
    string? Iban);
