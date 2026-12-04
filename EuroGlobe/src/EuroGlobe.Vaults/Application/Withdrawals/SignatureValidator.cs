using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>Second link: approvals from distinct Active members reach the vault's threshold (spec §11.2: active members only).</summary>
public sealed class SignatureValidator : WithdrawalHandler
{
    public override Task<ChainResult> HandleAsync(WithdrawalChainContext context, CancellationToken cancellationToken)
    {
        var approvals = context.Request.Approvals
            .Where(a => a.Decision == WithdrawalDecision.Approve && context.Vault.IsActiveMember(a.UserId))
            .Select(a => a.UserId)
            .Distinct()
            .Count();

        return approvals >= context.Vault.Threshold
            ? PassOnAsync(context, cancellationToken)
            : Task.FromResult(Stop($"{approvals} of {context.Vault.Threshold} required approvals from active members."));
    }
}
