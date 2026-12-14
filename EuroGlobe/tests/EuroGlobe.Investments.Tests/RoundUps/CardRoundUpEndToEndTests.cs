using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Investments.Tests.RoundUps;

// SCR-21/22 end to end on PostgreSQL: member 1's real login, KYC, 2FA and cards, member 2's real accounts and card
// payments, and this module's real round-up. Only the market price is fixed (no internet in tests).
[Collection(PostgresCollection.Name)]
public sealed class CardRoundUpEndToEndTests(PostgresFixture postgres)
{
    private sealed class RealApi(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Demo:EnableAdminEndpoints", "true");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPriceSource>();
                services.AddSingleton<IPriceSource>(new FakePriceSource(AssetType.Crypto, 40000m));
            });
        }

        public async Task MigrateAllAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            var contexts = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name!.StartsWith("EuroGlobe."))
                .SelectMany(a => a.GetTypes())
                .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(DbContext)));
            foreach (var type in contexts)
            {
                if (scope.ServiceProvider.GetService(type) is DbContext db)
                {
                    await db.Database.MigrateAsync();
                }
            }
        }
    }

    [Fact]
    public async Task Coffee240_WithRoundUpsOn_ChargesPurchaseAndRoundUpAndBuysBitcoin()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var (client, userId) = await OnboardAsync(api, "jonas@example.com");
        var accountId = await PrimaryAccountAsync(client);
        await JsonAsync(await client.PostAsJsonAsync($"/api/admin/accounts/{accountId}/deposit", new { amount = 100m }));
        // SCR-24: the user turns round-ups on, 1x into Bitcoin.
        await JsonAsync(await client.PutAsJsonAsync("/api/investments/round-up-settings",
            new { enabled = true, multiplier = 1, allocations = new[] { new { asset = "BTC", percent = 100m } } }));
        var card = await JsonAsync(await client.PostAsJsonAsync("/api/cards", new { accountId, type = "Virtual", dailyLimit = 100m }));
        var cardId = card.GetProperty("card").GetProperty("id").GetGuid();

        var receipt = await JsonAsync(await client.PostAsJsonAsync($"/api/cards/{cardId}/payments",
            new { amount = 2.40m, currency = "EUR", merchant = "Caffeine Roasters Vilnius" }));

        var transactionId = receipt.GetProperty("transactionId").GetGuid();
        var roundUp = await WaitForRoundUpAsync(api, transactionId);
        Assert.Equal((RoundUpStatus.Completed, 0.60m, (Guid?)accountId), (roundUp.Status, roundUp.AmountEur, roundUp.AccountId));
        var account = await client.GetFromJsonAsync<JsonElement>($"/api/accounts/{accountId}");
        Assert.Equal(97.00m, account.GetProperty("balance").GetDecimal()); // 100 - 2.40 purchase - 0.60 round-up
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();
        var holding = Assert.Single((await db.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.UserId == userId)).Holdings);
        Assert.Equal(("BTC", 0.000015m, 0.60m), (holding.AssetSymbol, holding.Units, holding.CostBasisEur));
    }

    [Fact]
    public async Task CardOnASecondAccount_RoundUpIsChargedToThatAccount()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var (client, _) = await OnboardAsync(api, "jonas@example.com");
        var primaryId = await PrimaryAccountAsync(client);
        var second = await JsonAsync(await client.PostAsJsonAsync("/api/accounts", new { currency = "EUR" }));
        var secondId = second.GetProperty("id").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/admin/accounts/{secondId}/deposit", new { amount = 100m }));
        await JsonAsync(await client.PutAsJsonAsync("/api/investments/round-up-settings",
            new { enabled = true, multiplier = 1, allocations = new[] { new { asset = "BTC", percent = 100m } } }));
        var card = await JsonAsync(await client.PostAsJsonAsync("/api/cards", new { accountId = secondId, type = "Virtual", dailyLimit = 100m }));
        var cardId = card.GetProperty("card").GetProperty("id").GetGuid();

        var receipt = await JsonAsync(await client.PostAsJsonAsync($"/api/cards/{cardId}/payments",
            new { amount = 2.40m, currency = "EUR", merchant = "Caffeine Roasters Vilnius" }));

        var roundUp = await WaitForRoundUpAsync(api, receipt.GetProperty("transactionId").GetGuid());
        Assert.Equal((RoundUpStatus.Completed, (Guid?)secondId), (roundUp.Status, roundUp.AccountId));
        Assert.Equal(97.00m, (await client.GetFromJsonAsync<JsonElement>($"/api/accounts/{secondId}")).GetProperty("balance").GetDecimal());
        Assert.Equal(0m, (await client.GetFromJsonAsync<JsonElement>($"/api/accounts/{primaryId}")).GetProperty("balance").GetDecimal());
    }

    [Fact]
    public async Task Coffee240_WithRoundUpsOff_ChargesOnlyThePurchase()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var (client, _) = await OnboardAsync(api, "jonas@example.com");
        var accountId = await PrimaryAccountAsync(client);
        await JsonAsync(await client.PostAsJsonAsync($"/api/admin/accounts/{accountId}/deposit", new { amount = 100m }));
        var card = await JsonAsync(await client.PostAsJsonAsync("/api/cards", new { accountId, type = "Virtual", dailyLimit = 100m }));
        var cardId = card.GetProperty("card").GetProperty("id").GetGuid();

        await JsonAsync(await client.PostAsJsonAsync($"/api/cards/{cardId}/payments",
            new { amount = 2.40m, currency = "EUR", merchant = "Caffeine Roasters Vilnius" }));
        await Task.Delay(500); // give a (wrong) background round-up time to happen

        var account = await client.GetFromJsonAsync<JsonElement>($"/api/accounts/{accountId}");
        Assert.Equal(97.60m, account.GetProperty("balance").GetDecimal());
    }

    private static async Task<RoundUpReceipt> WaitForRoundUpAsync(RealApi api, Guid transactionId)
    {
        for (var i = 0; i < 200; i++)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var receipt = await scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>()
                .RoundUpReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.TransactionId == transactionId);
            if (receipt is { Status: not RoundUpStatus.Pending and not RoundUpStatus.Charged })
            {
                return receipt;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The round-up was not finished.");
    }

    // Registers (SCR-01A), logs in, uploads the ID document and finishes 2FA (SCR-02) with a real code; the user is
    // then KYC-verified (member 1 needs the document before 2FA, ADR-S004).
    private static async Task<(HttpClient Client, Guid UserId)> OnboardAsync(RealApi api, string email)
    {
        var anonymous = api.CreateClient();
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        await JsonAsync(await anonymous.PostAsJsonAsync("/api/users/register", new
        {
            legalType = "Local", fullName = "Jonas Kazlauskas", email, password = "secret123",
            country = "LT", phone = "+37060012345", address = "Gedimino pr. 12-4, Vilnius",
            kyc = new { documentType = "IdCard", documentNumber = "AB123456", consent = true },
            local = new { personalCode = "39405120001" },
        }));
        var login = await JsonAsync(await anonymous.PostAsJsonAsync("/api/auth/login", new { email, password = "secret123" }));
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        using (var form = new MultipartFormDataContent { { new StringContent("IdentityDocument"), "kind" } })
        {
            var file = new ByteArrayContent([.. "%PDF-1.7\n%%EOF"u8]);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(file, "file", "id_card.pdf");
            await JsonAsync(await client.PostAsync("/api/users/me/documents", form));
        }

        var setupKey = (await JsonAsync(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("setupKey").GetString()!;
        await JsonAsync(await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code = Totp(setupKey, step) }));
        return (client, login.GetProperty("userId").GetGuid());
    }

    // The primary EUR account that Accounts opens when Identity publishes UserVerified.
    private static async Task<Guid> PrimaryAccountAsync(HttpClient client)
    {
        for (var i = 0; i < 100; i++)
        {
            var accounts = await client.GetFromJsonAsync<List<JsonElement>>("/api/accounts");
            if (accounts!.Count > 0)
            {
                return accounts[0].GetProperty("id").GetGuid();
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The primary account was not opened.");
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // RFC 6238, as an authenticator app computes it (SHA-1, 30 s, 6 digits).
    private static string Totp(string setupKey, long step)
    {
        var secret = Base32(setupKey.Replace("-", ""));
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(secret, counter);
        var binary = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0x0F)) & 0x7FFFFFFF;
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] Base32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('='))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(char.ToUpperInvariant(c));
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        return [.. bytes];
    }
}
