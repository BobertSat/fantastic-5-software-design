using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Vaults.Application.Withdrawals;

public sealed class WithdrawalChainContext(Vault vault, WithdrawalRequest request)
{
    public Vault Vault { get; } = vault;

    public WithdrawalRequest Request { get; } = request;
}

public sealed record ChainResult(bool Succeeded, string? StoppedBy, string? Reason)
{
    public static readonly ChainResult Passed = new(true, null, null);
}

/// <summary>
/// Chain of Responsibility (spec §6.7, Fig. 12, SCR-20): each link checks one thing and either passes the
/// withdrawal on or stops it with a reason. A stop is a result, not an exception, so the caller can reject the request.
/// </summary>
public abstract class WithdrawalHandler
{
    private WithdrawalHandler? _next;

    public WithdrawalHandler SetNext(WithdrawalHandler next)
    {
        _next = next;
        return next;
    }

    public abstract Task<ChainResult> HandleAsync(WithdrawalChainContext context, CancellationToken cancellationToken);

    protected Task<ChainResult> PassOnAsync(WithdrawalChainContext context, CancellationToken cancellationToken) =>
        _next is not null ? _next.HandleAsync(context, cancellationToken) : Task.FromResult(ChainResult.Passed);

    protected ChainResult Stop(string reason) => new(false, GetType().Name, reason);
}
