namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>Last link: pays the reserved money out, with the request id as the payment reference.</summary>
public sealed class ExecutePaymentHandler(IVaultAccountGateway gateway) : WithdrawalHandler
{
    public override async Task<ChainResult> HandleAsync(WithdrawalChainContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        try
        {
            await gateway.TransferReservedAsync(context.Vault.AccountId!.Value, request.ToIban, request.Amount, request.Id, cancellationToken);
        }
        catch (VaultAccountException ex)
        {
            return Stop("The payment was refused: " + ex.Message);
        }

        return await PassOnAsync(context, cancellationToken);
    }
}
