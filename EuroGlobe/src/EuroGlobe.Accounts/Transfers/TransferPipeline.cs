using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Accounts.Transfers;

public sealed class TransferPipeline
{
    private readonly TransferHandler _first;
    private readonly TransferHandler _reservedPayoutFirst;

    public TransferPipeline(
        IAccountRepository accounts,
        ITransactionRepository ledger,
        IAuditLog audit,
        IScaService sca,
        ISepaGateway sepa,
        IClock clock)
    {
        var first = new RequestValidationHandler();
        first.SetNext(new AccountStatusHandler())
             .SetNext(new RecipientResolverHandler(accounts))
             .SetNext(new BalanceHandler())
             .SetNext(new ScaHandler(sca))
             .SetNext(new ExecuteTransferHandler(accounts, ledger, audit, sepa, clock));

        _first = first;

        // Payout of reserved money approved elsewhere (vault signers already passed SCA), so no ScaHandler.
        var payout = new RequestValidationHandler();
        payout.SetNext(new AccountStatusHandler())
              .SetNext(new RecipientResolverHandler(accounts))
              .SetNext(new ReservedBalanceHandler())
              .SetNext(new ExecuteTransferHandler(accounts, ledger, audit, sepa, clock));

        _reservedPayoutFirst = payout;
    }

    public Task RunAsync(TransferContext ctx, CancellationToken ct = default)
        => _first.HandleAsync(ctx, ct);

    public Task RunReservedPayoutAsync(TransferContext ctx, CancellationToken ct = default)
        => _reservedPayoutFirst.HandleAsync(ctx, ct);
}