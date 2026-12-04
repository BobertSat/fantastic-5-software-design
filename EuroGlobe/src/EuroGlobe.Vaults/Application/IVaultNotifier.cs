using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Vaults.Application;

[JsonConverter(typeof(JsonStringEnumConverter<VaultNotificationKind>))]
public enum VaultNotificationKind
{
    WithdrawalCreated,
    WithdrawalExecuted,
    WithdrawalRejected,
    WithdrawalExpired,
}

public sealed record VaultNotification(VaultNotificationKind Kind, Guid VaultId, Guid WithdrawalId, IReadOnlyList<Guid> Recipients);

// Spec §9.5 "notify signers"; a placeholder until there is a push channel (ADR-V005).
public interface IVaultNotifier
{
    Task NotifyAsync(VaultNotification notification, CancellationToken cancellationToken = default);
}

internal sealed class LoggingVaultNotifier(ILogger<LoggingVaultNotifier> logger) : IVaultNotifier
{
    public Task NotifyAsync(VaultNotification notification, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Vault {VaultId}: {Kind} for withdrawal {WithdrawalId}, notifying {Recipients}",
            notification.VaultId, notification.Kind, notification.WithdrawalId, string.Join(", ", notification.Recipients));
        return Task.CompletedTask;
    }
}
