namespace EuroGlobe.Contracts.Interfaces;

public sealed record CardValidationResult(bool IsValid, Guid AccountId, Guid UserId, string? FailureReason = null);

public interface ICardService
{
    Task<CardValidationResult> ValidateForPaymentAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives back the daily-limit amount reserved by a successful <see cref="ValidateForPaymentAsync"/> when the payment
    /// did not go through after all (e.g. the debit failed). Optional: the default does nothing (ADR-S006).
    /// </summary>
    Task ReleaseAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default) => Task.CompletedTask;
}