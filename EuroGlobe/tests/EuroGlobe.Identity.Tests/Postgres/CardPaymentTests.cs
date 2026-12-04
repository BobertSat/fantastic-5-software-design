using System.Net.Http.Json;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Cards;
using EuroGlobe.Payments.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>
/// The shared <see cref="ICardService"/> with member 2's real <see cref="CardPaymentService"/> and Accounts module
/// (spec §11.1 "Card frozen? Payments rejected"; ADR-S006).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class CardPaymentTests(PostgresFixture postgres)
{
    private sealed record Setup(IdentityDbApi Api, HttpClient Client, Guid UserId, Guid AccountId, Guid CardId);

    /// <summary>A Verified user with an account holding <paramref name="balance"/> and a card with the given limit.</summary>
    private async Task<Setup> SetupAsync(decimal balance = 1_000m, decimal limit = 100m)
    {
        var api = new IdentityDbApi(await postgres.CreateDatabaseAsync());
        var (client, userId, _, _) = await api.OnboardAsync(TestSupport.Local());
        await using var scope = api.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<AccountManagementService>().CreateAsync(userId, "EUR");
        if (balance > 0)
        {
            await scope.ServiceProvider.GetRequiredService<IAccountService>().CreditAsync(account.Id, balance, "Test deposit");
        }

        var response = await client.PostAsJsonAsync("/api/cards",
            new IssueCardRequest { AccountId = account.Id, Type = CardType.Virtual, DailyLimit = limit }, IdentityDbApi.Json);
        var card = (await response.Content.ReadFromJsonAsync<IssuedCard>(IdentityDbApi.Json))!.Card;
        return new Setup(api, client, userId, account.Id, card.Id);
    }

    private static async Task<CardPaymentResult> PayAsync(Setup s, decimal amount)
    {
        await using var scope = s.Api.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var payments = new CardPaymentService(sp.GetRequiredService<ICardService>(), sp.GetRequiredService<IAccountService>(), sp.GetRequiredService<IEventBus>());
        return await payments.ProcessAsync(s.CardId, amount, "EUR", "Caffeine Roasters Vilnius");
    }

    private static async Task<CardValidationResult> ValidateAsync(Setup s, Guid cardId, decimal amount)
    {
        await using var scope = s.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICardService>().ValidateForPaymentAsync(cardId, amount);
    }

    private static async Task<decimal> SpentTodayAsync(Setup s) =>
        (await s.Client.GetFromJsonAsync<CardView>($"/api/cards/{s.CardId}", IdentityDbApi.Json))!.SpentToday;

    [Fact]
    public async Task Payment_WithAnActiveCard_GoesThroughAndCountsTowardsTheLimit()
    {
        var s = await SetupAsync();
        await using var api = s.Api;

        // SCR-22: EUR 2.40. Only the purchase is charged and checked; Investments charges the 0.60 round-up itself (ADR-I001).
        var result = await PayAsync(s, 2.40m);

        Assert.True(result.Success, result.FailureReason);
        Assert.Equal(2.40m, result.TotalCharged);
        Assert.Equal(2.40m, await SpentTodayAsync(s));
        await using var scope = s.Api.Services.CreateAsyncScope();
        Assert.Equal(997.60m, await scope.ServiceProvider.GetRequiredService<IAccountService>().GetBalanceAsync(s.AccountId));
    }

    [Fact]
    public async Task Payment_FrozenCard_IsDeclinedAndTheAccountIsUntouched()
    {
        var s = await SetupAsync();
        await using var api = s.Api;
        await s.Client.PostAsync($"/api/cards/{s.CardId}/freeze", null);

        var result = await PayAsync(s, 10m);

        Assert.False(result.Success);
        Assert.Equal("CARD_FROZEN", result.FailureReason);
        await using var scope = s.Api.Services.CreateAsyncScope();
        Assert.Equal(1_000m, await scope.ServiceProvider.GetRequiredService<IAccountService>().GetBalanceAsync(s.AccountId));
        Assert.Contains(s.Api.Audit.Entries, e => e.Action == CardPaymentAuthorizer.DeclinedAuditAction && e.Details!.StartsWith("CARD_FROZEN"));
    }

    [Fact]
    public async Task Validate_DailyLimit_IsEnforcedAndResetsTheNextDayInVilnius()
    {
        var s = await SetupAsync(limit: 100m);
        await using var api = s.Api;

        Assert.True((await ValidateAsync(s, s.CardId, 60m)).IsValid);
        var overLimit = await ValidateAsync(s, s.CardId, 40.01m);
        Assert.True((await ValidateAsync(s, s.CardId, 40m)).IsValid);
        s.Api.Clock.UtcNow = s.Api.Clock.UtcNow.AddDays(1);
        var nextDay = await ValidateAsync(s, s.CardId, 100m);

        Assert.Equal("DAILY_LIMIT_EXCEEDED", overLimit.FailureReason);
        Assert.Equal(s.AccountId, overLimit.AccountId);
        Assert.True(nextDay.IsValid);
    }

    [Fact]
    public async Task Validate_ManyPaymentsAtOnce_NeverGoOverTheLimit()
    {
        var s = await SetupAsync(limit: 1_000m);
        await using var api = s.Api;

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => ValidateAsync(s, s.CardId, 200m)));

        Assert.Equal(5, results.Count(r => r.IsValid));
        Assert.All(results.Where(r => !r.IsValid), r => Assert.Equal("DAILY_LIMIT_EXCEEDED", r.FailureReason));
        Assert.Equal(1_000m, await SpentTodayAsync(s));
    }

    [Fact]
    public async Task Release_GivesBackTheReservedAmount()
    {
        var s = await SetupAsync(limit: 100m);
        await using var api = s.Api;
        await ValidateAsync(s, s.CardId, 80m);

        await using (var scope = s.Api.Services.CreateAsyncScope())
        {
            var cards = scope.ServiceProvider.GetRequiredService<ICardService>();
            await cards.ReleaseAsync(s.CardId, 80m);
            await cards.ReleaseAsync(Guid.NewGuid(), 10m); // unknown card: nothing happens
            await cards.ReleaseAsync(s.CardId, 0m);
        }

        Assert.Equal(0m, await SpentTodayAsync(s));
        Assert.True((await ValidateAsync(s, s.CardId, 100m)).IsValid);
    }

    [Fact]
    public async Task Validate_ExpiredCancelledUnknownOrNonPositive_AreDeclined()
    {
        var s = await SetupAsync();
        await using var api = s.Api;

        var zero = await ValidateAsync(s, s.CardId, 0m);
        var unknown = await ValidateAsync(s, Guid.NewGuid(), 10m);
        s.Api.Clock.UtcNow = s.Api.Clock.UtcNow.AddYears(4);
        var expired = await ValidateAsync(s, s.CardId, 10m);
        await s.Api.WithDbAsync(db => db.Cards.ExecuteUpdateAsync(c => c.SetProperty(x => x.Status, CardStatus.Cancelled)));
        var cancelled = await ValidateAsync(s, s.CardId, 10m);

        Assert.Equal("INVALID_AMOUNT", zero.FailureReason);
        Assert.Equal(new CardValidationResult(false, Guid.Empty, Guid.Empty, "CARD_NOT_FOUND"), unknown);
        Assert.Equal("CARD_EXPIRED", expired.FailureReason);
        Assert.Equal("CARD_CANCELLED", cancelled.FailureReason);
    }

    [Fact]
    public async Task Payment_DebitFails_TheLimitStaysReservedUnlessReleased()
    {
        // Documents today's CardPaymentService behaviour (ADR-S006): it doesn't call ReleaseAsync yet.
        var s = await SetupAsync(balance: 0m, limit: 100m);
        await using var api = s.Api;

        var result = await PayAsync(s, 50m);

        Assert.False(result.Success);
        Assert.Equal(50m, await SpentTodayAsync(s));
    }
}
