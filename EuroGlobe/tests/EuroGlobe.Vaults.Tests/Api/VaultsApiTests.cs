using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Tests.Postgres;

namespace EuroGlobe.Vaults.Tests.Api;

[Collection(PostgresCollection.Name)]
public sealed class VaultsApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _laura = Guid.NewGuid();
    private readonly Guid _tomas = Guid.NewGuid();
    private string _connectionString = "";
    private ApiFactory _api = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(_connectionString);
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private HttpClient As(Guid user) => _api.ClientFor(user);

    private async Task<Guid> CreateAsync()
    {
        var response = await As(_admin).PostAsJsonAsync("/api/vaults", new { name = "Flat Vilnius Rent", currency = "EUR", members = new[] { _laura, _tomas } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await ApiFactory.ReadProblemAsync(response);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Post_Returns201_WithLocation_AndCamelCaseVault()
    {
        var response = await As(_admin).PostAsJsonAsync("/api/vaults", new { name = "Flat Vilnius Rent", currency = "EUR", members = new[] { _laura, _tomas }, threshold = 2 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetGuid();
        Assert.EndsWith($"/api/vaults/{id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Forming", body.GetProperty("status").GetString());
        Assert.Equal(2, body.GetProperty("threshold").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("balance").ValueKind);
        Assert.Equal("Admin", body.GetProperty("members")[0].GetProperty("role").GetString());
        Assert.Equal("Invited", body.GetProperty("members")[1].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Post_Invalid_Is400_WithFieldErrors()
    {
        var response = await As(_admin).PostAsJsonAsync("/api/vaults", new { name = "", currency = "USD", members = Array.Empty<Guid>() });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Post_MalformedBody_Is400_WithTheSameCode()
    {
        var json = new StringContent("""{ "name": "Fund", "members": ["not-a-guid"] }""", Encoding.UTF8, "application/json");

        await AssertProblemAsync(await As(_admin).PostAsync("/api/vaults", json), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task WithoutUserHeader_Is401()
    {
        await AssertProblemAsync(await _api.CreateClient().GetAsync("/api/vaults"), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task OldXUserIdHeader_WithoutLogin_Is401()
    {
        // The vault placeholder accepted this header in Development; the shared current user only reads the login token.
        await using var api = new ApiFactory(_connectionString) { UseTestUser = false };
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", _admin.ToString());

        await AssertProblemAsync(await client.GetAsync("/api/vaults"), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task Invite_ByInvitedMember_Is403()
    {
        var id = await CreateAsync();

        var response = await As(_laura).PostAsJsonAsync($"/api/vaults/{id}/invitations", new { userId = Guid.NewGuid() });

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "NOT_VAULT_ADMIN");
    }

    [Fact]
    public async Task Invite_ByEmail_Returns200_WithTheMembersName_AndUnknownEmailIs400()
    {
        var id = await CreateAsync();
        var jonas = _api.Directory.Add("jonas@example.com", "Jonas K.");

        var response = await As(_admin).PostAsJsonAsync($"/api/vaults/{id}/invitations", new { email = "jonas@example.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var members = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("members").EnumerateArray().ToList();
        var invited = Assert.Single(members, m => m.GetProperty("userId").GetGuid() == jonas.UserId);
        Assert.Equal("Jonas K.", invited.GetProperty("displayName").GetString());

        var unknown = await As(_admin).PostAsJsonAsync($"/api/vaults/{id}/invitations", new { email = "ghost@example.com" });
        await AssertProblemAsync(unknown, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Invite_WithoutUserId_Is400()
    {
        var id = await CreateAsync();

        await AssertProblemAsync(await As(_admin).PostAsJsonAsync($"/api/vaults/{id}/invitations", new { }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Get_NotAMember_Is404()
    {
        var id = await CreateAsync();

        await AssertProblemAsync(await As(Guid.NewGuid()).GetAsync($"/api/vaults/{id}"), HttpStatusCode.NotFound, "VAULT_NOT_FOUND");
    }

    [Fact]
    public async Task Accept_Twice_Is409()
    {
        var id = await CreateAsync();
        await As(_laura).PostAsync($"/api/vaults/{id}/invitations/accept", null);

        await AssertProblemAsync(await As(_laura).PostAsync($"/api/vaults/{id}/invitations/accept", null), HttpStatusCode.Conflict, "INVITATION_NOT_OPEN");
    }

    [Fact]
    public async Task Finalize_WithTwoMembers_Is422()
    {
        var id = await CreateAsync();
        await As(_laura).PostAsync($"/api/vaults/{id}/invitations/accept", null);
        await As(_tomas).PostAsync($"/api/vaults/{id}/invitations/decline", null);

        await AssertProblemAsync(await As(_admin).PostAsync($"/api/vaults/{id}/finalize", null), (HttpStatusCode)422, "NOT_ENOUGH_MEMBERS");
    }

    [Fact]
    public async Task FullFlow_Create_Invite_Accept_Finalize_Get()
    {
        var id = await CreateAsync();
        var jonas = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK, (await As(_admin).PostAsJsonAsync($"/api/vaults/{id}/invitations", new { userId = jonas })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(_laura).PostAsync($"/api/vaults/{id}/invitations/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await As(_tomas).PostAsync($"/api/vaults/{id}/invitations/accept", null)).StatusCode);

        var finalized = await (await As(_admin).PostAsync($"/api/vaults/{id}/finalize", null)).Content.ReadFromJsonAsync<JsonElement>();
        var mine = await As(_laura).GetFromJsonAsync<JsonElement>("/api/vaults");
        var one = await As(_tomas).GetFromJsonAsync<JsonElement>($"/api/vaults/{id}");

        Assert.Equal("Active", finalized.GetProperty("status").GetString());
        Assert.True(Iban.IsValid(finalized.GetProperty("iban").GetString()));
        Assert.Equal(0m, finalized.GetProperty("balance").GetDecimal());
        Assert.Equal("Declined", finalized.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("userId").GetGuid() == jonas).GetProperty("status").GetString());
        Assert.Equal(id, Assert.Single(mine.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(finalized.GetProperty("iban").GetString(), one.GetProperty("iban").GetString());
        Assert.Equal(new[] { "VAULT_CREATED", "VAULT_MEMBER_INVITED", "VAULT_INVITATION_ACCEPTED", "VAULT_INVITATION_ACCEPTED", "VAULT_FINALIZED" }, _api.Audit.Actions);
    }
}
