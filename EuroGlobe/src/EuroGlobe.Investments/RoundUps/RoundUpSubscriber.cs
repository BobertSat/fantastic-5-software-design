using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Investments.RoundUps;

// Listens for PaymentCompleted (published by Payments after the purchase is charged) and invests the round-up.
// The event bus runs each handler in the background and catches its errors, so a failing round-up never
// affects the payment (spec §3.3 fault isolation, ADR-I001). IEventBus is a singleton, so each event gets its own scope.
internal sealed class RoundUpSubscriber(IEventBus events, IServiceScopeFactory scopes, ILogger<RoundUpSubscriber> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        events.Subscribe<PaymentCompleted>(HandleAsync);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal async Task HandleAsync(PaymentCompleted payment, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RoundUpInvestor>().InvestAsync(payment, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Round-up of payment {TransactionId} failed.", payment.TransactionId);
        }
    }
}
