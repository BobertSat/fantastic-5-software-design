using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EuroGlobe.Mortgages.Tests.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>
/// Phase 12: the mortgage flow with every teammate module real and no fakes. Member 1's registration, login (JWT),
/// 2FA/KYC, SCA and audit log; member 2's accounts. Only the HTTP API is used, as the React app will.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RealModulesEndToEndTests(PostgresFixture postgres)
{
    private sealed class RealApi(string connectionString, bool simulatedClock = false) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Jobs:UseSimulatedClock", simulatedClock ? "true" : "false");
            builder.UseSetting("Demo:EnableAdminEndpoints", "true");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
        }
    }

    /// <summary>A signed-in, verified customer with their authenticator.</summary>
    private sealed class Customer(HttpClient client, Guid accountId, Authenticator authenticator)
    {
        public HttpClient Client { get; } = client;

        public Guid AccountId { get; } = accountId;

        public Authenticator Authenticator { get; } = authenticator;

        public async Task<decimal> BalanceAsync()
        {
            var accounts = await Client.GetFromJsonAsync<JsonElement>("/api/accounts");
            return accounts.EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == AccountId).GetProperty("balance").GetDecimal();
        }
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>
    /// SCR-01A → login → ID upload → SCR-02 2FA (which verifies KYC and opens the primary EUR account, Table 8.1).
    /// Member 1 finishes onboarding only once the ID document is on file (ADR-S004).
    /// </summary>
    private static async Task<Customer> OnboardAsync(RealApi api, string email, string personalCode)
    {
        var client = api.CreateClient();
        await JsonAsync(await client.PostAsJsonAsync("/api/users/register", new
        {
            legalType = "Local",
            fullName = "Jonas Kazlauskas",
            email,
            password = "secret123",
            country = "LT",
            phone = "+37060012345",
            address = "Gedimino pr. 12-4, Vilnius",
            kyc = new { documentType = "IdCard", documentNumber = "AB123456", consent = true },
            local = new { personalCode },
        }), HttpStatusCode.Created);

        var login = await JsonAsync(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "secret123" }), HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        using (var form = new MultipartFormDataContent { { new StringContent("IdentityDocument"), "kind" } })
        {
            var file = new ByteArrayContent([.. "%PDF-1.7\n%%EOF"u8]);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(file, "file", "id_card.pdf");
            await JsonAsync(await client.PostAsync("/api/users/me/documents", form), HttpStatusCode.Created);
        }

        var setup = await JsonAsync(await client.PostAsync("/api/auth/2fa/setup", null), HttpStatusCode.OK);
        var authenticator = new Authenticator(setup.GetProperty("setupKey").GetString()!);
        var status = await JsonAsync(await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code = await authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.Equal("Verified", status.GetProperty("kycStatus").GetString());

        // The primary account is opened by an event handler; give it a moment.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var accounts = await client.GetFromJsonAsync<JsonElement>("/api/accounts");
            if (accounts.GetArrayLength() > 0)
            {
                return new Customer(client, accounts[0].GetProperty("id").GetGuid(), authenticator);
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("The primary account was not opened.");
    }

    private static object Application(Guid accountId) => new
    {
        propertyValue = 250_000m,
        downPayment = 50_000m,
        amount = 200_000m,
        termMonths = 300,
        purpose = "Primary",
        netMonthlyIncome = 4_800m,
        existingMonthlyDebt = 250m,
        accountId,
        incomeProofDocumentRef = "uploads/bank_statement.pdf",
        creditCheckConsent = true,
    };

    [Fact]
    public async Task MortgageFlow_WithEveryRealModule_WorksEndToEnd()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync(migrate: false));
        var jonas = await OnboardAsync(api, "jonas.k@euroglobe.lt", "39405120001");

        var applied = await JsonAsync(await jonas.Client.PostAsJsonAsync("/api/mortgages", Application(jonas.AccountId)), HttpStatusCode.Created);
        Assert.Equal("Approved", applied.GetProperty("state").GetString());
        var id = applied.GetProperty("id").GetGuid();

        await JsonAsync(await jonas.Client.PostAsJsonAsync($"/api/mortgages/{id}/rate-decision", new { rateType = "Variable" }), HttpStatusCode.OK);

        var wrongCode = await jonas.Client.PostAsJsonAsync($"/api/mortgages/{id}/sign", new { totpCode = "000000" });
        Assert.Equal("SCA_FAILED", (await MortgagesApi.ReadProblemAsync(wrongCode)).GetProperty("code").GetString());

        var signed = await JsonAsync(await jonas.Client.PostAsJsonAsync($"/api/mortgages/{id}/sign", new { totpCode = await jonas.Authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.Equal(("Active", 1_072.31m), (signed.GetProperty("state").GetString(), signed.GetProperty("monthlyPayment").GetDecimal()));
        Assert.Equal(200_000m, await jonas.BalanceAsync()); // member 2's ledger received the disbursement
        var listed = (await jonas.Client.GetFromJsonAsync<JsonElement>("/api/mortgages"))[0];
        Assert.Equal(("Active", 0.0415m), (listed.GetProperty("state").GetString(), listed.GetProperty("annualRate").GetDecimal()));

        var repaid = await JsonAsync(await jonas.Client.PostAsJsonAsync($"/api/mortgages/{id}/amortize",
            new { amount = 10_000m, mode = "ReducePayment", totpCode = await jonas.Authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.Equal(1_018.69m, repaid.GetProperty("monthlyPayment").GetDecimal());
        Assert.Equal(190_000m, await jonas.BalanceAsync());

        var audit = await api.CreateClient().GetFromJsonAsync<JsonElement>("/api/admin/audit?take=200");
        var actions = audit.EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Contains("MORTGAGE_DISBURSED", actions);
        Assert.Contains("MORTGAGE_EARLY_REPAYMENT", actions); // member 1's append-only audit log
    }

    [Fact]
    public async Task Mortgage_WithoutLoginOrSomeoneElsesAccount_IsRefused()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync(migrate: false));
        var jonas = await OnboardAsync(api, "jonas.k@euroglobe.lt", "39405120001");
        var other = await OnboardAsync(api, "ona@example.com", "48001010005");

        var anonymous = await api.CreateClient().PostAsJsonAsync("/api/mortgages", Application(jonas.AccountId));
        var foreignAccount = await other.Client.PostAsJsonAsync("/api/mortgages", Application(jonas.AccountId));

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreignAccount.StatusCode);
    }

    /// <summary>The demo in <c>Mortgages.http</c>, request by request, so a teammate can rely on it (Phase 11/12).</summary>
    [Fact]
    public async Task DemoScript_FromQuoteToTermination_RunsAsWritten()
    {
        await using var api = new RealApi(await postgres.CreateDatabaseAsync(migrate: false), simulatedClock: true);
        var admin = api.CreateClient();
        var jonas = await OnboardAsync(api, "jonas.k@euroglobe.lt", "39405120001");
        var client = jonas.Client;
        async Task<JsonElement> Details(Guid id) => await client.GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");
        async Task Advance(int days) => await JsonAsync(await admin.PostAsJsonAsync("/api/admin/clock/advance", new { days }), HttpStatusCode.OK);
        async Task RunJob() => await JsonAsync(await admin.PostAsync("/api/admin/jobs/mortgage-repayments/run", null), HttpStatusCode.OK);
        async Task Deposit(decimal amount) =>
            await JsonAsync(await admin.PostAsJsonAsync($"/api/admin/accounts/{jonas.AccountId}/deposit", new { amount }), HttpStatusCode.OK);

        // 1-3: quote, an approved and a rejected application
        var quote = await JsonAsync(await client.PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 }), HttpStatusCode.OK);
        Assert.Equal([1_017.41m, 1_072.31m], quote.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("monthlyPayment").GetDecimal()));
        var id = (await JsonAsync(await client.PostAsJsonAsync("/api/mortgages", Application(jonas.AccountId)), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var poor = JsonSerializer.SerializeToElement(Application(jonas.AccountId)).Deserialize<Dictionary<string, object>>()!;
        poor["netMonthlyIncome"] = 2_000m;
        Assert.Equal("Rejected", (await JsonAsync(await client.PostAsJsonAsync("/api/mortgages", poor), HttpStatusCode.Created)).GetProperty("state").GetString());

        // 6-10: variable rate, sign, Euribor up
        await JsonAsync(await client.PostAsJsonAsync($"/api/mortgages/{id}/rate-decision", new { rateType = "Variable" }), HttpStatusCode.OK);
        await JsonAsync(await client.PostAsJsonAsync($"/api/mortgages/{id}/sign", new { totpCode = await jonas.Authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.Equal(300, (await client.GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).GetArrayLength());
        var euribor = await JsonAsync(await admin.PutAsJsonAsync("/api/admin/euribor", new { rate = 0.0375m }), HttpStatusCode.OK);
        Assert.Equal(1, euribor.GetProperty("mortgagesUpdated").GetInt32());
        Assert.Equal(1_186.73m, (await Details(id)).GetProperty("monthlyPayment").GetDecimal());

        // 11-13: pay the seller, miss installment 1, pay it
        await JsonAsync(await client.PostAsJsonAsync($"/api/accounts/{jonas.AccountId}/transfers",
            new { toIban = "DE89370400440532013000", amount = 200_000.00m, currency = "EUR", totpCode = await jonas.Authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.Equal(0m, await jonas.BalanceAsync());
        await Advance(32);
        await RunJob();
        Assert.Equal("Delinquent", (await Details(id)).GetProperty("state").GetString());
        await Deposit(2_000m);
        var paid = await JsonAsync(await client.PostAsync($"/api/mortgages/{id}/payments", null), HttpStatusCode.OK);
        Assert.Equal(("Active", 1_186.73m), (paid.GetProperty("state").GetString(), paid.GetProperty("amountPaid").GetDecimal()));

        // 14: early repayment
        await Deposit(10_000m);
        await JsonAsync(await client.GetAsync($"/api/mortgages/{id}/amortize/preview?amount=10000"), HttpStatusCode.OK);
        var early = await JsonAsync(await client.PostAsJsonAsync($"/api/mortgages/{id}/amortize",
            new { amount = 10_000m, mode = "ReduceTerm", totpCode = await jonas.Authenticator.NextCodeAsync() }), HttpStatusCode.OK);
        Assert.True(early.GetProperty("remainingTermMonths").GetInt32() < 299);

        // 15-16: no money any more -> Delinquent -> after more than 90 days, Terminated
        await Advance(32);
        await RunJob();
        Assert.Equal("Delinquent", (await Details(id)).GetProperty("state").GetString());
        await Advance(91);
        await RunJob();
        var closed = await Details(id);
        Assert.Equal(("Closed", "Terminated"), (closed.GetProperty("state").GetString(), closed.GetProperty("closureReason").GetString()));
        var history = await client.GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history");
        Assert.Equal(["UnderReview", "Approved", "Active", "Delinquent", "Active", "Delinquent", "Closed"],
            history.EnumerateArray().Select(h => h.GetProperty("to").GetString()));
        await JsonAsync(await admin.PostAsync("/api/admin/clock/reset", null), HttpStatusCode.OK);
    }

    /// <summary>
    /// RFC 6238 (HMAC-SHA1, 30 s, 6 digits), written here independently of member 1's implementation. Each code is
    /// used once, so every call returns the code of a later time step, within the ±1 step the server accepts; after
    /// three codes in one window it waits for the next one.
    /// </summary>
    private sealed class Authenticator(string setupKey)
    {
        private readonly byte[] _secret = Base32Decode(setupKey.Replace("-", ""));
        private long _lastStep = long.MinValue;

        private static long CurrentStep => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;

        public async Task<string> NextCodeAsync()
        {
            while (_lastStep + 1 > CurrentStep + 1)
            {
                await Task.Delay(500);
            }

            var step = Math.Max(_lastStep + 1, CurrentStep - 1);
            _lastStep = step;
            Span<byte> counter = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(counter, step);
            var hash = HMACSHA1.HashData(_secret, counter);
            var offset = hash[^1] & 0x0F;
            var value = (BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset)) & 0x7FFFFFFF) % 1_000_000;
            return value.ToString("D6");
        }

        private static byte[] Base32Decode(string text)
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
}
