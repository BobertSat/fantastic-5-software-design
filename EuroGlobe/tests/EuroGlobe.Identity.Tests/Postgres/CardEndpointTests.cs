using System.Net;
using System.Net.Http.Json;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Cards;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>Card issuance and management through HTTP on PostgreSQL (spec §9.2, SCR-21; ADR-S006).</summary>
[Collection(PostgresCollection.Name)]
public sealed class CardEndpointTests(PostgresFixture postgres)
{
    private const string Cards = "/api/cards";

    private async Task<IdentityDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync());

    private static async Task<string?> CodeOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Extensions["code"]?.ToString();

    /// <summary>An account in member 2's (in-memory) Accounts module.</summary>
    private static async Task<Guid> OpenAccountAsync(IdentityDbApi api, Guid userId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AccountManagementService>().CreateAsync(userId, "EUR")).Id;
    }

    private static async Task<IssuedCard> IssueAsync(HttpClient client, Guid accountId, CardType type = CardType.Virtual, decimal? limit = null, string? pin = null)
    {
        var response = await client.PostAsJsonAsync(Cards, new IssueCardRequest { AccountId = accountId, Type = type, DailyLimit = limit, Pin = pin }, IdentityDbApi.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IssuedCard>(IdentityDbApi.Json))!;
    }

    private static async Task<CardView> PostAsync(HttpClient client, string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await client.PostAsync(path, null);
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CardView>(IdentityDbApi.Json))!;
    }

    [Fact]
    public async Task Issue_VirtualCard_Returns201WithTheFullNumberOnceAndDefaults()
    {
        await using var api = await ApiAsync();
        var (client, userId, _, _) = await api.OnboardAsync(TestSupport.Local());
        var accountId = await OpenAccountAsync(api, userId);

        var issued = await IssueAsync(client, accountId);

        Assert.True(CardNumber.IsValid(issued.CardNumber));
        Assert.Equal(CardNumber.Mask(issued.CardNumber), issued.Card.MaskedNumber);
        Assert.Equal(CardStatus.Active, issued.Card.Status);
        Assert.Equal(CardRules.DefaultDailyLimit, issued.Card.DailyLimit);
        Assert.Equal("Jonas Kazlauskas", issued.Card.HolderName);
        Assert.False(issued.Card.HasPin);
        Assert.Equal(CardRules.ExpiryFor(CardRules.LimitDay(api.Clock.UtcNow)), issued.Card.ExpiryDate);
        Assert.Contains(api.Audit.Entries, e => e.Action == "CARD_ISSUED" && e.EntityId == issued.Card.Id.ToString());

        // The full number is never stored, and later reads only show the masked one.
        var stored = await api.WithDbAsync(db => db.Database.SqlQueryRaw<string>("SELECT row_to_json(c)::text AS \"Value\" FROM identity.cards c").SingleAsync());
        Assert.DoesNotContain(issued.CardNumber, stored);
        var again = await client.GetFromJsonAsync<CardView>($"{Cards}/{issued.Card.Id}", IdentityDbApi.Json);
        Assert.Equal(issued.Card.MaskedNumber, again!.MaskedNumber);
    }

    [Fact]
    public async Task Issue_PhysicalCard_StoresOnlyAHashOfThePin()
    {
        await using var api = await ApiAsync();
        var (client, userId, _, _) = await api.OnboardAsync(TestSupport.Local());

        var issued = await IssueAsync(client, await OpenAccountAsync(api, userId), CardType.Physical, 500m, "2841");

        Assert.True(issued.Card.HasPin);
        Assert.Equal(500m, issued.Card.DailyLimit);
        var pinHash = await api.WithDbAsync(async db => (await db.Cards.SingleAsync()).PinHash);
        Assert.NotNull(pinHash);
        Assert.DoesNotContain("2841", pinHash);
    }

    [Fact]
    public async Task Issue_UserNotVerified_Returns422()
    {
        await using var api = await ApiAsync();
        var login = await api.RegisterAndLoginAsync(TestSupport.Local()); // Pending: no 2FA yet
        var accountId = await OpenAccountAsync(api, login.UserId);

        var response = await api.ClientWithToken(login.Token).PostAsJsonAsync(Cards,
            new IssueCardRequest { AccountId = accountId, Type = CardType.Virtual }, IdentityDbApi.Json);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("KYC_NOT_VERIFIED", await CodeOf(response));
    }

    [Fact]
    public async Task Issue_OnSomeoneElsesAccount_Returns403()
    {
        await using var api = await ApiAsync();
        var (client, _, _, _) = await api.OnboardAsync(TestSupport.Local());
        var strangersAccount = await OpenAccountAsync(api, Guid.NewGuid());

        var response = await client.PostAsJsonAsync(Cards, new IssueCardRequest { AccountId = strangersAccount, Type = CardType.Virtual }, IdentityDbApi.Json);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Issue_InvalidRequest_Returns400WithEveryField()
    {
        await using var api = await ApiAsync();
        var (client, _, _, _) = await api.OnboardAsync(TestSupport.Local());

        var physicalWithoutPin = await client.PostAsJsonAsync(Cards, new IssueCardRequest { Type = CardType.Physical, DailyLimit = 0m }, IdentityDbApi.Json);
        var virtualWithPin = await client.PostAsJsonAsync(Cards, new IssueCardRequest { AccountId = Guid.NewGuid(), Type = CardType.Virtual, Pin = "2841" }, IdentityDbApi.Json);
        var noType = await client.PostAsJsonAsync(Cards, new IssueCardRequest { AccountId = Guid.NewGuid() }, IdentityDbApi.Json);

        Assert.Equal(["accountId", "dailyLimit", "pin"], (await physicalWithoutPin.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.Order());
        Assert.Equal(["pin"], (await virtualWithPin.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
        Assert.Equal(["type"], (await noType.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
    }

    [Fact]
    public async Task ListAndGet_ShowOnlyTheCallersCards()
    {
        await using var api = await ApiAsync();
        var (jonas, jonasId, _, _) = await api.OnboardAsync(TestSupport.Local());
        var (carlos, carlosId, _, _) = await api.OnboardAsync(TestSupport.Foreign());
        var first = await IssueAsync(jonas, await OpenAccountAsync(api, jonasId));
        api.Clock.UtcNow = api.Clock.UtcNow.AddMinutes(1);
        var second = await IssueAsync(jonas, await OpenAccountAsync(api, jonasId));
        var carlosCard = await IssueAsync(carlos, await OpenAccountAsync(api, carlosId));

        var mine = await jonas.GetFromJsonAsync<List<CardView>>(Cards, IdentityDbApi.Json);
        var someoneElses = await jonas.GetAsync($"{Cards}/{carlosCard.Card.Id}");
        var unknown = await jonas.GetAsync($"{Cards}/{Guid.NewGuid()}");
        var anonymous = await api.CreateClient().GetAsync(Cards);

        Assert.Equal([second.Card.Id, first.Card.Id], mine!.Select(c => c.Id));
        Assert.Equal(HttpStatusCode.Forbidden, someoneElses.StatusCode);
        Assert.Equal("CARD_NOT_FOUND", await CodeOf(unknown));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task FreezeUnfreezeCancel_FollowTheStateMachine()
    {
        await using var api = await ApiAsync();
        var (client, userId, _, _) = await api.OnboardAsync(TestSupport.Local());
        var id = (await IssueAsync(client, await OpenAccountAsync(api, userId))).Card.Id;

        Assert.Equal(CardStatus.Frozen, (await PostAsync(client, $"{Cards}/{id}/freeze")).Status);
        var frozenAgain = await client.PostAsync($"{Cards}/{id}/freeze", null);
        Assert.Equal(CardStatus.Active, (await PostAsync(client, $"{Cards}/{id}/unfreeze")).Status);
        Assert.Equal(CardStatus.Cancelled, (await PostAsync(client, $"{Cards}/{id}/cancel")).Status);
        var unfreezeCancelled = await client.PostAsync($"{Cards}/{id}/unfreeze", null);

        Assert.Equal(HttpStatusCode.Conflict, frozenAgain.StatusCode);
        Assert.Equal("INVALID_CARD_STATE", await CodeOf(unfreezeCancelled));
        Assert.Equal(["CARD_ISSUED", "CARD_FROZEN", "CARD_UNFROZEN", "CARD_CANCELLED"],
            api.Audit.Entries.Where(e => e.EntityType == "Card").Select(e => e.Action));
    }

    [Fact]
    public async Task ChangeLimit_LoweringIsFree_RaisingNeedsAFresh2faCode()
    {
        await using var api = await ApiAsync();
        var (client, userId, setupKey, usedStep) = await api.OnboardAsync(TestSupport.Local());
        var id = (await IssueAsync(client, await OpenAccountAsync(api, userId), limit: 500m)).Card.Id;

        async Task<HttpResponseMessage> ChangeAsync(decimal limit, string? code = null) =>
            await client.PutAsJsonAsync($"{Cards}/{id}/limit", new ChangeCardLimitRequest { DailyLimit = limit, TotpCode = code }, IdentityDbApi.Json);

        var lower = await ChangeAsync(200m);
        var raiseWithoutCode = await ChangeAsync(2_000m);
        var raiseWithUsedCode = await ChangeAsync(2_000m, IdentityDbApi.CodeAt(setupKey, usedStep));
        var raise = await ChangeAsync(2_000m, IdentityDbApi.CodeAt(setupKey, usedStep + 1));
        var tooHigh = await ChangeAsync(10_000.01m, IdentityDbApi.CodeAt(setupKey, usedStep + 1));

        Assert.Equal(200m, (await lower.Content.ReadFromJsonAsync<CardView>(IdentityDbApi.Json))!.DailyLimit);
        Assert.Equal("SCA_FAILED", await CodeOf(raiseWithoutCode));
        Assert.Equal("SCA_FAILED", await CodeOf(raiseWithUsedCode));
        Assert.Equal(2_000m, (await raise.Content.ReadFromJsonAsync<CardView>(IdentityDbApi.Json))!.DailyLimit);
        Assert.Equal(HttpStatusCode.BadRequest, tooHigh.StatusCode);
    }

    [Fact]
    public async Task ChangePin_PhysicalCardWith2faCode_ChangesTheHash()
    {
        await using var api = await ApiAsync();
        var (client, userId, setupKey, usedStep) = await api.OnboardAsync(TestSupport.Local());
        var accountId = await OpenAccountAsync(api, userId);
        var physical = (await IssueAsync(client, accountId, CardType.Physical, pin: "2841")).Card.Id;
        var virtualCard = (await IssueAsync(client, accountId)).Card.Id;
        var before = await api.WithDbAsync(async db => (await db.Cards.SingleAsync(c => c.Id == physical)).PinHash);

        async Task<HttpResponseMessage> ChangeAsync(Guid id, string pin, string? code) =>
            await client.PostAsJsonAsync($"{Cards}/{id}/pin", new ChangeCardPinRequest { NewPin = pin, TotpCode = code }, IdentityDbApi.Json);

        var weakPin = await ChangeAsync(physical, "1234", IdentityDbApi.CodeAt(setupKey, usedStep + 1));
        var noCode = await ChangeAsync(physical, "7302", null);
        var onVirtual = await ChangeAsync(virtualCard, "7302", IdentityDbApi.CodeAt(setupKey, usedStep + 1));
        var ok = await ChangeAsync(physical, "7302", IdentityDbApi.CodeAt(setupKey, usedStep + 1));

        Assert.Equal(HttpStatusCode.BadRequest, weakPin.StatusCode);
        Assert.Equal("SCA_FAILED", await CodeOf(noCode));
        Assert.Equal("CARD_HAS_NO_PIN", await CodeOf(onVirtual));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.NotEqual(before, await api.WithDbAsync(async db => (await db.Cards.SingleAsync(c => c.Id == physical)).PinHash));
        Assert.Contains(api.Audit.Entries, e => e.Action == "CARD_PIN_CHANGED");
    }

    [Fact]
    public async Task CancelledCard_SettingsCanNoLongerChange()
    {
        await using var api = await ApiAsync();
        var (client, userId, _, _) = await api.OnboardAsync(TestSupport.Local());
        var id = (await IssueAsync(client, await OpenAccountAsync(api, userId))).Card.Id;
        await PostAsync(client, $"{Cards}/{id}/cancel");

        var response = await client.PutAsJsonAsync($"{Cards}/{id}/limit", new ChangeCardLimitRequest { DailyLimit = 100m }, IdentityDbApi.Json);

        Assert.Equal("INVALID_CARD_STATE", await CodeOf(response));
    }
}
