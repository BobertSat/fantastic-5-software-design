using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Audit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>The append-only, hash-chained audit log on a real PostgreSQL database (spec §3.4, ADR-S005).</summary>
[Collection(PostgresCollection.Name)]
public sealed class AuditLogTests(PostgresFixture postgres)
{
    /// <summary>The real API with the real audit log (not a recording fake) and the demo admin endpoints on.</summary>
    private sealed class Api(string connectionString, bool adminEndpoints = true) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
            builder.UseSetting("Demo:EnableAdminEndpoints", adminEndpoints ? "true" : "false");
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task LogAsync(ServiceProvider provider, string action, Guid? userId = null, string? details = null)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuditLog>().LogAsync(userId, action, "User", "e-1", details);
    }

    private static async Task<T> WithScopeAsync<T>(ServiceProvider provider, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = provider.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private static async Task<List<AuditEntry>> EntriesAsync(ServiceProvider provider) =>
        await WithScopeAsync(provider, sp => sp.GetRequiredService<AuditDbContext>().Entries.AsNoTracking().OrderBy(e => e.Sequence).ToListAsync());

    private static Task<AuditVerification> VerifyAsync(ServiceProvider provider) =>
        WithScopeAsync(provider, sp => sp.GetRequiredService<IAuditTrail>().VerifyAsync(CancellationToken.None));

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Log_ChainsEachEntryToThePreviousOne()
    {
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", await postgres.CreateDatabaseAsync()));
        var userId = Guid.CreateVersion7();

        await LogAsync(provider, "FIRST", userId, "a");
        await LogAsync(provider, "SECOND");
        await LogAsync(provider, "THIRD", details: "c");

        var entries = await EntriesAsync(provider);
        Assert.Equal(["FIRST", "SECOND", "THIRD"], entries.Select(e => e.Action));
        Assert.Equal(AuditHash.Genesis, entries[0].PreviousHash);
        Assert.Equal(entries[0].Hash, entries[1].PreviousHash);
        Assert.Equal(entries[1].Hash, entries[2].PreviousHash);
        Assert.All(entries, e => Assert.Equal(AuditHash.Compute(e.PreviousHash, e), e.Hash));
        Assert.Equal(userId, entries[0].UserId);
        var verification = await VerifyAsync(provider);
        Assert.True(verification.Valid);
        Assert.Equal(3, verification.EntriesChecked);
    }

    [Fact]
    public async Task Log_ManyWritersAtOnce_StillFormOneUnbrokenChain()
    {
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", await postgres.CreateDatabaseAsync()));

        await Task.WhenAll(Enumerable.Range(0, 25).Select(i => LogAsync(provider, $"PARALLEL_{i}")));

        var verification = await VerifyAsync(provider);
        Assert.True(verification.Valid);
        Assert.Equal(25, verification.EntriesChecked);
        Assert.Equal(25, (await EntriesAsync(provider)).Select(e => e.PreviousHash).Distinct().Count());
    }

    [Theory]
    [InlineData("UPDATE audit.audit_entries SET details = 'changed'", "UPDATE")]
    [InlineData("DELETE FROM audit.audit_entries", "DELETE")]
    [InlineData("TRUNCATE audit.audit_entries", "TRUNCATE")]
    public async Task Database_RefusesToChangeOrRemoveEntries(string sql, string operation)
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await LogAsync(provider, "KEEP_ME");

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connectionString, sql));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Contains($"{operation} is not allowed", error.MessageText);
        Assert.Single(await EntriesAsync(provider));
    }

    [Fact]
    public async Task Verify_EntryChangedBehindTheTriggersBack_IsFoundByTheHashChain()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await LogAsync(provider, "ONE");
        await LogAsync(provider, "TWO", details: "amount=100");
        await LogAsync(provider, "THREE");
        var second = (await EntriesAsync(provider))[1].Sequence;

        // A database superuser can switch the trigger off; the hash chain still gives the change away.
        await ExecuteAsync(connectionString, $"""
            ALTER TABLE audit.audit_entries DISABLE TRIGGER USER;
            UPDATE audit.audit_entries SET details = 'amount=1' WHERE sequence = {second};
            ALTER TABLE audit.audit_entries ENABLE TRIGGER USER;
            """);

        var verification = await VerifyAsync(provider);
        Assert.False(verification.Valid);
        Assert.Equal(second, verification.FirstBrokenSequence);
    }

    [Fact]
    public async Task Verify_EntryRemovedBehindTheTriggersBack_IsFound()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        await LogAsync(provider, "ONE");
        await LogAsync(provider, "TWO");
        await LogAsync(provider, "THREE");
        var entries = await EntriesAsync(provider);

        await ExecuteAsync(connectionString, $"""
            ALTER TABLE audit.audit_entries DISABLE TRIGGER USER;
            DELETE FROM audit.audit_entries WHERE sequence = {entries[1].Sequence};
            ALTER TABLE audit.audit_entries ENABLE TRIGGER USER;
            """);

        Assert.Equal(entries[2].Sequence, (await VerifyAsync(provider)).FirstBrokenSequence);
    }

    [Fact]
    public async Task Verify_EmptyLog_IsValid()
    {
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", await postgres.CreateDatabaseAsync()));

        var verification = await VerifyAsync(provider);

        Assert.True(verification.Valid);
        Assert.Equal(0, verification.EntriesChecked);
        Assert.Null(verification.FirstBrokenSequence);
    }

    [Fact]
    public async Task Api_RegistrationAndLoginLandInTheAuditLog_AndTheAdminEndpointsShowAndVerifyIt()
    {
        await using var api = new Api(await postgres.CreateDatabaseAsync());
        var client = api.CreateClient();
        var registered = await client.PostAsJsonAsync("/api/users/register", TestSupport.Local(), Json);
        var userId = (await registered.Content.ReadFromJsonAsync<RegistrationResult>(Json))!.UserId;
        await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = "jonas@example.com", Password = "secret123" }, Json);
        await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = "jonas@example.com", Password = "wrong-password1" }, Json);

        var all = await client.GetFromJsonAsync<List<AuditEntryView>>("/api/admin/audit", Json);
        var mine = await client.GetFromJsonAsync<List<AuditEntryView>>($"/api/admin/audit?userId={userId}&take=2", Json);
        var verification = await client.GetFromJsonAsync<AuditVerification>("/api/admin/audit/verify", Json);

        Assert.Equal(["LOGIN_FAILED", "LOGIN_SUCCEEDED", "USER_REGISTERED"], all!.Select(e => e.Action));
        Assert.Equal(2, mine!.Count);
        Assert.All(mine, e => Assert.Equal(userId, e.UserId));
        Assert.True(verification!.Valid);
        Assert.Equal(3, verification.EntriesChecked);
    }

    [Fact]
    public async Task Api_AdminEndpoints_AreOffByDefault()
    {
        await using var api = new Api(await postgres.CreateDatabaseAsync(), adminEndpoints: false);

        var response = await api.CreateClient().GetAsync("/api/admin/audit/verify");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
