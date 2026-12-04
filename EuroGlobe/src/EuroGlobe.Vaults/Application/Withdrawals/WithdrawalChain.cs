using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Vaults.Application.Withdrawals;

// Balance -> Signature -> ExecutePayment, in the order of spec Fig. 12. It never changes the request; the caller applies the result.
public sealed class WithdrawalChain
{
    private readonly WithdrawalHandler _first;

    public WithdrawalChain(IVaultAccountGateway gateway)
    {
        var first = new BalanceValidator(gateway);
        first.SetNext(new SignatureValidator())
             .SetNext(new ExecutePaymentHandler(gateway));
        _first = first;
    }

    public Task<ChainResult> RunAsync(Vault vault, WithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(request);
        if (request.VaultId != vault.Id)
        {
            throw new ArgumentException("The request belongs to another vault.", nameof(request));
        }

        return _first.HandleAsync(new WithdrawalChainContext(vault, request), cancellationToken);
    }
}
