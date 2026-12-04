using EuroGlobe.Vaults.Application;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// Wraps the real in-memory gateway; a test can make chosen operations fail or slow down, and count calls.
internal sealed class FailingVaultAccountGateway(InMemoryVaultAccountGateway inner) : IVaultAccountGateway, IVaultDemoFunding
{
    private int _openCalls;

    public InMemoryVaultAccountGateway Inner => inner;

    private readonly Lock _lock = new();
    private readonly List<string> _calls = [];

    public HashSet<string> Failing { get; } = [];

    // Operations that throw an unexpected (non-account) error instead.
    public HashSet<string> Crashing { get; } = [];

    public IReadOnlyList<string> Calls
    {
        get { lock (_lock) { return [.. _calls]; } }
    }

    public TimeSpan OpenDelay { get; set; }

    public TimeSpan TransferDelay { get; set; }

    public TimeSpan ReleaseDelay { get; set; }

    // A release of exactly this amount fails, so a test can make one request fail and others succeed.
    public decimal? FailReleaseOf { get; set; }
    public HashSet<string> Failing { get; } = [];

    public TimeSpan OpenDelay { get; set; }

    public int OpenCalls => Volatile.Read(ref _openCalls);

    public async Task<VaultAccount> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _openCalls);
        if (OpenDelay > TimeSpan.Zero)
        {
            await Task.Delay(OpenDelay, cancellationToken);
        }

        Check("Open");
        return await inner.OpenGroupAccountAsync(ownerId, currency, cancellationToken);
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        Check("Read");
        return inner.GetBalanceAsync(accountId, cancellationToken);
    }

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        Check("Read");
        return inner.GetAvailableBalanceAsync(accountId, cancellationToken);
    }

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default)
    {
        Check("Reserve");
        return inner.ReserveAsync(accountId, amount, cancellationToken);
    }

    public async Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default)
    {
        if (ReleaseDelay > TimeSpan.Zero)
        {
            await Task.Delay(ReleaseDelay, cancellationToken);
        }

        Check("Release");
        if (FailReleaseOf == amount)
        {
            throw new VaultAccountException(VaultAccountException.AccountNotFound, "Release failed in the test.");
        }

        await inner.ReleaseAsync(accountId, amount, cancellationToken);
    }

    public async Task TransferReservedAsync(Guid accountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default)
    {
        if (TransferDelay > TimeSpan.Zero)
        {
            await Task.Delay(TransferDelay, cancellationToken);
        }

        Check("Transfer");
        await inner.TransferReservedAsync(accountId, toIban, amount, reference, cancellationToken);
    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default)
    {
        Check("Release");
        return inner.ReleaseAsync(accountId, amount, cancellationToken);
    }

    public Task TransferReservedAsync(Guid accountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default)
    {
        Check("Transfer");
        return inner.TransferReservedAsync(accountId, toIban, amount, reference, cancellationToken);
    }

    public Task DepositAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        inner.DepositAsync(accountId, amount, cancellationToken);

    private void Check(string operation)
    {
        lock (_lock)
        {
            _calls.Add(operation);
        }

        if (Crashing.Contains(operation))
        {
            throw new InvalidOperationException($"{operation} crashed in the test.");
        }

        if (Failing.Contains(operation))
        {
            throw new VaultAccountException(VaultAccountException.AccountNotFound, $"{operation} failed in the test.");
        }
    }
}
