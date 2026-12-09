using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Accounts.Tests.Postgres;

// The real API on PostgreSQL with member 1's real login, KYC, TOTP, audit log and event bus: nothing is faked.
internal sealed class RealApi(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        builder.UseSetting("Demo:EnableAdminEndpoints", "true");
        builder.UseSetting("Identity:Jwt:SigningKey", "");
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

internal static class Onboarding
{
    // RFC 6238, as an authenticator app computes it (member 1's Totp: SHA-1, 30 s, 6 digits).
    internal static string Totp(string setupKey, long step)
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

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // SCR-01A "Upload ID / Passport": Identity only finishes onboarding once the ID document is on file (ADR-S004).
    internal static async Task UploadIdDocumentAsync(HttpClient client)
    {
        using var form = new MultipartFormDataContent { { new StringContent("IdentityDocument"), "kind" } };
        var file = new ByteArrayContent([.. "%PDF-1.7\n%%EOF"u8]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "id_card.pdf");
        await JsonAsync(await client.PostAsync("/api/users/me/documents", form));
    }

    internal sealed record Customer(HttpClient Client, Guid UserId, string SetupKey, long Step);

    // Registers (SCR-01A), logs in and finishes 2FA (SCR-02) with a real code; the user is then KYC-verified.
    internal static async Task<Customer> OnboardAsync(RealApi api, string email)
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
        await UploadIdDocumentAsync(client);
        var setupKey = (await JsonAsync(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("setupKey").GetString()!;
        await JsonAsync(await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code = Totp(setupKey, step) }));
        return new Customer(client, login.GetProperty("userId").GetGuid(), setupKey, step);
    }

    // The primary EUR account that Accounts opens when Identity publishes UserVerified.
    internal static async Task<Guid> PrimaryAccountAsync(HttpClient client)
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
}

[Collection(PostgresCollection.Name)]
public class OnboardingToTransferTests(PostgresFixture postgres)
{
    [Fact]
    public async Task RegisterVerifyLogin_GetsAPrimaryAccount_ThatCanReceiveAndSendMoney()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync());
        await api.MigrateAllAsync();
        var anonymous = api.CreateClient();
        var step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;

        // Register (SCR-01A) and log in: KYC is still Pending.
        await Onboarding.JsonAsync(await anonymous.PostAsJsonAsync("/api/users/register", new
        {
            legalType = "Local", fullName = "Jonas Kazlauskas", email = "jonas@example.com", password = "secret123",
            country = "LT", phone = "+37060012345", address = "Gedimino pr. 12-4, Vilnius",
            kyc = new { documentType = "IdCard", documentNumber = "AB123456", consent = true },
            local = new { personalCode = "39405120001" },
        }));
        var login = await Onboarding.JsonAsync(await anonymous.PostAsJsonAsync("/api/auth/login", new { email = "jonas@example.com", password = "secret123" }));
        var userId = login.GetProperty("userId").GetGuid();
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/accounts")).StatusCode);
        var beforeKyc = await client.PostAsJsonAsync("/api/accounts", new { currency = "EUR" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, beforeKyc.StatusCode);

        // Upload the ID (SCR-01A), then set up 2FA (SCR-02): the user becomes Verified and Accounts opens the
        // primary EUR account.
        await Onboarding.UploadIdDocumentAsync(client);
        var setupKey = (await Onboarding.JsonAsync(await client.PostAsync("/api/auth/2fa/setup", null))).GetProperty("setupKey").GetString()!;
        await Onboarding.JsonAsync(await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code = Onboarding.Totp(setupKey, step) }));

        JsonElement primary = default;
        for (var i = 0; i < 100 && primary.ValueKind == JsonValueKind.Undefined; i++)
        {
            var accounts = await client.GetFromJsonAsync<List<JsonElement>>("/api/accounts");
            primary = accounts!.FirstOrDefault();
            await Task.Delay(50);
        }

        Assert.Equal("EUR", primary.GetProperty("currency").GetString());
        var accountId = primary.GetProperty("id").GetGuid();

        // Fund it, then send money with the next authenticator code (the real TOTP check).
        await Onboarding.JsonAsync(await client.PostAsJsonAsync($"/api/admin/accounts/{accountId}/deposit", new { amount = 100m }));
        var transfer = await Onboarding.JsonAsync(await client.PostAsJsonAsync($"/api/accounts/{accountId}/transfers",
            new { toIban = "DE89370400440532013000", amount = 25m, currency = "EUR", totpCode = Onboarding.Totp(setupKey, step + 1) }));
        Assert.Equal("completed", transfer.GetProperty("status").GetString());

        var account = await client.GetFromJsonAsync<JsonElement>($"/api/accounts/{accountId}");
        Assert.Equal(75m, account.GetProperty("balance").GetDecimal());

        // Every money movement is in the stored, append-only audit log (member 1's).
        var actions = (await client.GetFromJsonAsync<List<JsonElement>>($"/api/admin/audit?userId={userId}&take=100"))!
            .Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Contains("ACCOUNT_CREATED", actions);
        Assert.Contains("ACCOUNT_CREDIT", actions);
        Assert.Contains("TRANSFER_SENT", actions);
    }
}
