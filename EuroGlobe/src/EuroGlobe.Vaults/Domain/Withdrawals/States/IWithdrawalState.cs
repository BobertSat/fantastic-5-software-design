namespace EuroGlobe.Vaults.Domain.Withdrawals.States;

/// <summary>
/// State pattern (spec §6.3, applied to vault withdrawals per the traceability table; SCR-17–20): each status
/// decides what approve, reject, expire, execute and fail do. The terminal states refuse everything.
/// </summary>
internal interface IWithdrawalState
{
    WithdrawalStatus Status { get; }

    void Approve(WithdrawalRequest request, Guid userId, DateTimeOffset now);

    void Reject(WithdrawalRequest request, Guid userId, DateTimeOffset now);

    void Expire(WithdrawalRequest request, DateTimeOffset now);

    void MarkExecuted(WithdrawalRequest request, DateTimeOffset now);

    void Fail(WithdrawalRequest request, string reason, DateTimeOffset now);
}
