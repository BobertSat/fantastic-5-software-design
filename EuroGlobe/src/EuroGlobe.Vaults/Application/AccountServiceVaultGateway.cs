using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Vaults.Application;

/// <summary>
/// The vault's group account in the accounts module (ADR-V002). Account refusals become
/// <see cref="VaultAccountException"/>s, so the vault service and the approval chain don't depend on the accounts module.
/// </summary>
internal sealed class AccountServiceVaultGateway(IAccountService accounts) : IVaultAccountGateway
{
    public async Task<VaultAccount> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default)
    {
        var account = await Call(() => accounts.OpenGroupAccountAsync(ownerId, currency, cancellationToken));
        return new VaultAccount(account.Id, account.Iban);
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Call(() => accounts.GetBalanceAsync(accountId, cancellationToken));

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Call(() => accounts.GetAvailableBalanceAsync(accountId, cancellationToken));

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        Call(async () =>
        {
            await accounts.ReserveAsync(accountId, amount, cancellationToken);
            return true;
        });

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        Call(async () =>
        {
            await accounts.ReleaseAsync(accountId, amount, cancellationToken);
            return true;
        });

    // The accounts module pays a reference only once, so a retry after a crash can't pay twice.
    public Task TransferReservedAsync(Guid accountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) =>
        Call(() => accounts.TransferReservedAsync(accountId, toIban, amount, reference, cancellationToken));

    internal static VaultAccountException Translate(AccountOperationException ex) => new(
        ex.Code == AccountOperationException.ValidationFailed ? VaultAccountException.InvalidAmount : ex.Code,
        ex.Message);

    private static async Task<T> Call<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (AccountOperationException ex)
        {
            throw Translate(ex);
        }
    }
}
