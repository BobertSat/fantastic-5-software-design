using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Accounts.Services;

// Spec Table 8.1: finishing onboarding (SCR-02) "initializes primary Account". Identity publishes UserVerified for it.
internal sealed class PrimaryAccountOpener(IEventBus events, IServiceScopeFactory scopes) : IHostedService
{
    public const string Currency = "EUR";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        events.Subscribe<UserVerified>(OpenAsync);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task OpenAsync(UserVerified verified, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var management = scope.ServiceProvider.GetRequiredService<AccountManagementService>();
        if ((await management.ListByUserAsync(verified.UserId, cancellationToken)).Count == 0)
        {
            await management.CreateAsync(verified.UserId, Currency, cancellationToken: cancellationToken);
        }
    }
}
