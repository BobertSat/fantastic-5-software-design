using EuroGlobe.Vaults.Application;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

internal sealed class FakeVaultNotifier : IVaultNotifier
{
    private readonly Lock _lock = new();
    private readonly List<VaultNotification> _sent = [];

    public bool Throw { get; set; }

    public Action? OnNotify { get; set; }

    public IReadOnlyList<VaultNotification> Sent
    {
        get { lock (_lock) { return [.. _sent]; } }
    }

    public Task NotifyAsync(VaultNotification notification, CancellationToken cancellationToken = default)
    {
        if (Throw)
        {
            throw new InvalidOperationException("Push service is down.");
        }

        lock (_lock)
        {
            _sent.Add(notification);
        }

        OnNotify?.Invoke();
        return Task.CompletedTask;
    }
}
