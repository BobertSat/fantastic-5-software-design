namespace EuroGlobe.Vaults.Application;

/// <summary>
/// Exactly what the vault needs from its group account in the accounts module (ADR-V002). Only the registration
/// changes when Contracts can open group accounts and pay out reserved funds.
/// </summary>
public interface IVaultAccountGateway
{
    Task<VaultAccount> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default);

    Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default);

    Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default);

    Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default);

    // Pays reserved money out; the reference (the withdrawal request id) goes on the payment so it can be traced.
    Task TransferReservedAsync(Guid accountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default);
}

public sealed record VaultAccount(Guid AccountId, string Iban);

// Only the temporary in-memory gateway can do this; the demo deposit endpoint uses it.
public interface IVaultDemoFunding
{
    Task DepositAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default);
}

// What the account refused, independent of how the accounts module reports it.
public sealed class VaultAccountException(string code, string message) : Exception(message)
{
    public const string AccountNotFound = "ACCOUNT_NOT_FOUND";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string InvalidAmount = "INVALID_AMOUNT";

    public string Code { get; } = code;
}
