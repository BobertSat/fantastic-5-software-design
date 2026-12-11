using EuroGlobe.Vaults.Domain.Withdrawals;

namespace EuroGlobe.Vaults.Application.Withdrawals;

public sealed record CreateWithdrawalRequest(decimal? Amount, string? ToIban, string? Reason, string? TotpCode);

public sealed record WithdrawalCreatedView(Guid Id, WithdrawalStatus Status, int Approvals, int Required, DateTimeOffset ExpiresAt);

public sealed record WithdrawalDecisionView(WithdrawalStatus Status, int Approvals, int Required, string? FailureReason, ChainStep? FailedStep);

public sealed record WithdrawalVoteView(Guid UserId, WithdrawalDecision Decision, DateTimeOffset At);

public sealed record WithdrawalView(
    Guid Id,
    Guid VaultId,
    Guid RequestedBy,
    decimal Amount,
    string ToIban,
    string Reason,
    WithdrawalStatus Status,
    int Approvals,
    int Required,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? DecidedAt,
    string? FailureReason,
    ChainStep? FailedStep,
    IReadOnlyList<WithdrawalVoteView> Votes);

public interface IWithdrawalService
{
    Task<WithdrawalCreatedView> CreateAsync(Guid vaultId, CreateWithdrawalRequest request, CancellationToken cancellationToken = default);

    Task<WithdrawalDecisionView> DecideAsync(Guid vaultId, Guid withdrawalId, WithdrawalDecision? decision, string? totpCode, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WithdrawalView>> ListAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<WithdrawalView> GetAsync(Guid vaultId, Guid withdrawalId, CancellationToken cancellationToken = default);
}
