using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>First link: the vault is Active and the money reserved for withdrawals still covers this one.</summary>
public sealed class BalanceValidator(IVaultAccountGateway gateway) : WithdrawalHandler
{
    public override async Task<ChainResult> HandleAsync(WithdrawalChainContext context, CancellationToken cancellationToken)
    {
        if (context.Vault is not { Status: VaultStatus.Active, AccountId: { } accountId })
        {
            return Stop("The vault is not active.");
        }

        decimal balance;
        decimal available;
        try
        {
            balance = await gateway.GetBalanceAsync(accountId, cancellationToken);
            available = await gateway.GetAvailableBalanceAsync(accountId, cancellationToken);
        }
        catch (VaultAccountException ex)
        {
            return Stop("The vault's account could not be read: " + ex.Message);
        }

        // Reservations are per account, not per request (as in IAccountService), so the account's total reserved amount is checked.
        var reserved = balance - available;
        var amount = context.Request.Amount;
        if (balance < amount || reserved < amount)
        {
            return Stop(FormattableString.Invariant($"Insufficient reserved funds: {amount:0.00} needed, {Math.Min(balance, reserved):0.00} reserved."));
        }

        return await PassOnAsync(context, cancellationToken);
    }
}
