using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Transfers;

public sealed class ScaHandler(IScaService sca) : TransferHandler
{
    private readonly IScaService _sca = sca;

    public override async Task HandleAsync(TransferContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(context.TotpCode))
        {
            throw new TransferException(TransferFailure.ValidationFailed, "TOTP code is required.");
        }

        var valid = await _sca.VerifyTotpAsync(context.From.OwnerId, context.TotpCode.Trim(), cancellationToken);
        if (!valid)
        {
            throw new TransferException(TransferFailure.Forbidden, "Invalid TOTP code.");
        }

        await PassOnAsync(context, cancellationToken);
    }
}
