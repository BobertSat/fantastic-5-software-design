using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.RoundUps;
using EuroGlobe.Investments.Tests.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace EuroGlobe.Investments.Tests.RoundUps;

[Collection(PostgresCollection.Name)]
public sealed class RoundUpSubscriberTests(PostgresFixture postgres)
{
    [Fact]
    public async Task PaymentCompletedOnTheEventBus_IsInvestedInTheBackground()
    {
        await using var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());
        var jonas = Guid.NewGuid();
        h.Accounts.AddAccount(jonas);
        await h.EnableAsync(jonas);
        var subscriber = Assert.IsType<RoundUpSubscriber>(Assert.Single(h.Provider.GetServices<IHostedService>()));
        await subscriber.StartAsync(CancellationToken.None);
        var payment = RoundUpHarness.Payment(jonas);

        // Payments publishes and returns at once (ADR-I001: the round-up never delays the payment).
        await h.Provider.GetRequiredService<IEventBus>().PublishAsync(payment);

        var receipt = await WaitForAsync(() => h.ReceiptAsync(payment.TransactionId), r => r?.Status == RoundUpStatus.Completed);
        Assert.Equal(0.60m, receipt!.AmountEur);
        Assert.Single(h.Accounts.Debits);
        await subscriber.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task HandlerThatThrows_IsCaughtAndLogged()
    {
        // No IAccountService registered: creating the investor fails inside the handler.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInvestmentsModule(TestSupport.Configuration());
        await using var provider = services.BuildServiceProvider();
        var subscriber = new RoundUpSubscriber(new Messaging.InMemoryEventBus(), provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RoundUpSubscriber>.Instance);

        var handle = subscriber.HandleAsync(new PaymentCompleted(Guid.NewGuid(), Guid.NewGuid(), 2.40m, 0.60m, "EUR"), CancellationToken.None);

        await handle; // does not throw
        Assert.True(handle.IsCompletedSuccessfully);
    }

    private static async Task<T> WaitForAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(50);
        }
    }
}
