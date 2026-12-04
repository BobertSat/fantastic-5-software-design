using EuroGlobe.Accounts.Services;
using EuroGlobe.Accounts.Tests.TestDoubles;
using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Accounts.Tests.Services;

public class PrimaryAccountOpenerTests
{
    private static async Task<ServiceProvider> StartModuleAsync()
    {
        var provider = new ServiceCollection()
            .AddSingleton<IClock>(new FakeClock())
            .AddSingleton<IEventBus, InMemoryEventBus>()
            .AddAccountsModule(new ConfigurationBuilder().Build())
            .BuildServiceProvider();
        foreach (var service in provider.GetServices<IHostedService>())
        {
            await service.StartAsync(CancellationToken.None);
        }

        return provider;
    }

    private static async Task<IReadOnlyList<AccountSummary>> WaitForAccountsAsync(ServiceProvider provider, Guid userId, int count)
    {
        for (var i = 0; i < 100; i++)
        {
            await using var scope = provider.CreateAsyncScope();
            var accounts = await scope.ServiceProvider.GetRequiredService<IAccountService>().GetAccountsAsync(userId);
            if (accounts.Count >= count)
            {
                return accounts;
            }

            await Task.Delay(20);
        }

        return [];
    }

    [Fact]
    public async Task UserVerified_OpensOneEurAccount()
    {
        await using var provider = await StartModuleAsync();
        var userId = Guid.NewGuid();

        await provider.GetRequiredService<IEventBus>().PublishAsync(new UserVerified(userId, "jonas@example.com", DateTimeOffset.UtcNow));

        var account = Assert.Single(await WaitForAccountsAsync(provider, userId, 1));
        Assert.Equal(PrimaryAccountOpener.Currency, account.Currency);
        Assert.Equal("Individual", account.Type);
    }

    [Fact]
    public async Task UserVerifiedTwice_StillOneAccount()
    {
        await using var provider = await StartModuleAsync();
        var userId = Guid.NewGuid();
        var bus = provider.GetRequiredService<IEventBus>();

        await bus.PublishAsync(new UserVerified(userId, "jonas@example.com", DateTimeOffset.UtcNow));
        await WaitForAccountsAsync(provider, userId, 1);
        await bus.PublishAsync(new UserVerified(userId, "jonas@example.com", DateTimeOffset.UtcNow));
        await Task.Delay(200);

        await using var scope = provider.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<IAccountService>().GetAccountsAsync(userId));
    }
}
