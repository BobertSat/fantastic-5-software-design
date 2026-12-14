using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Accounts.Tests.Postgres;

// SCR-21/22 with member 1's real cards: pay at a shop, the round-up is announced for Investments (spec §6.9).
[Collection(PostgresCollection.Name)]
public class CardPaymentEndToEndTests(PostgresFixture postgres)
{
    private static async Task<Guid> IssueCardAsync(HttpClient client, Guid accountId)
    {
        var issued = await Onboarding.JsonAsync(await client.PostAsJsonAsync("/api/cards",
            new { accountId, type = "Virtual", dailyLimit = 100m }));
        return issued.GetProperty("card").GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PayAsync(HttpClient client, Guid cardId, decimal amount, string currency = "EUR")
        => client.PostAsJsonAsync($"/api/cards/{cardId}/payments", new { amount, currency, merchant = "Caffeine Roasters Vilnius" });

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    [Fact]
    public async Task CardPayment_ChargesThePurchase_AndPublishesTheRoundUp()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var jonas = await Onboarding.OnboardAsync(api, "jonas@example.com");
        var accountId = await Onboarding.PrimaryAccountAsync(jonas.Client);
        await Onboarding.JsonAsync(await jonas.Client.PostAsJsonAsync($"/api/admin/accounts/{accountId}/deposit", new { amount = 100m }));
        var cardId = await IssueCardAsync(jonas.Client, accountId);
        var published = new TaskCompletionSource<PaymentCompleted>(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Services.GetRequiredService<IEventBus>().Subscribe<PaymentCompleted>((e, _) =>
        {
            published.TrySetResult(e);
            return Task.CompletedTask;
        });

        var receipt = await Onboarding.JsonAsync(await PayAsync(jonas.Client, cardId, 2.40m));

        Assert.Equal(2.40m, receipt.GetProperty("totalCharged").GetDecimal());
        Assert.Equal(0.60m, receipt.GetProperty("roundUpAmount").GetDecimal());
        var account = await jonas.Client.GetFromJsonAsync<JsonElement>($"/api/accounts/{accountId}");
        Assert.Equal(97.60m, account.GetProperty("balance").GetDecimal());
        var evt = await published.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new PaymentCompleted(receipt.GetProperty("transactionId").GetGuid(), jonas.UserId, 2.40m, 0.60m, "EUR", accountId), evt);
    }

    [Fact]
    public async Task FrozenCard_SomeoneElse_AndNotEnoughMoney_AreRefused()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var jonas = await Onboarding.OnboardAsync(api, "jonas@example.com");
        var accountId = await Onboarding.PrimaryAccountAsync(jonas.Client);
        var cardId = await IssueCardAsync(jonas.Client, accountId);
        var carlos = await Onboarding.OnboardAsync(api, "carlos@example.com");

        var noMoney = await PayAsync(jonas.Client, cardId, 2.40m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noMoney.StatusCode);
        Assert.Equal("INSUFFICIENT_FUNDS", await CodeAsync(noMoney));

        var notHis = await PayAsync(carlos.Client, cardId, 2.40m);
        Assert.Equal(HttpStatusCode.Forbidden, notHis.StatusCode);
        Assert.Equal("CARD_NOT_YOURS", await CodeAsync(notHis));

        await Onboarding.JsonAsync(await jonas.Client.PostAsync($"/api/cards/{cardId}/freeze", null));
        var frozen = await PayAsync(jonas.Client, cardId, 2.40m);
        Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
        Assert.Equal("CARD_FROZEN", await CodeAsync(frozen));

        // The refused payments gave their amounts back to today's limit.
        var card = await jonas.Client.GetFromJsonAsync<JsonElement>($"/api/cards/{cardId}");
        Assert.Equal(0m, card.GetProperty("spentToday").GetDecimal());
    }
}
