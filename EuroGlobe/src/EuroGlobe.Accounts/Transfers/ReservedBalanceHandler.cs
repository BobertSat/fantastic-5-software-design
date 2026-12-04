using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Transfers;

public sealed class ReservedBalanceHandler : TransferHandler
{
    public override Task HandleAsync(TransferContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (context.Amount > context.From.ReservedAmount)
        {
            throw new TransferException(TransferFailure.Unprocessable,
                "Insufficient reserved funds.", AccountOperationException.InsufficientFunds);
        }

        return PassOnAsync(context, cancellationToken);
    }
}
