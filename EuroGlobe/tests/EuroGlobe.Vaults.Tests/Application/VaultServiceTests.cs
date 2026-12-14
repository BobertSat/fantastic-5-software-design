using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Persistence;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Vaults.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class VaultServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _laura = Guid.NewGuid();
    private readonly Guid _tomas = Guid.NewGuid();
    private VaultsHarness _harness = null!;

    public async Task InitializeAsync() => _harness = new VaultsHarness(await postgres.CreateDatabaseAsync());

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private Task<VaultView> CreateAsync(int? threshold = null) =>
        _harness.AsAsync(_admin, s => s.CreateAsync(new CreateVaultRequest("Flat Vilnius Rent", "EUR", [_laura, _tomas], threshold)));

    private async Task<VaultView> ReadyAsync()
    {
        var vault = await CreateAsync();
        await _harness.AsAsync(_laura, s => s.AcceptAsync(vault.Id));
        await _harness.AsAsync(_tomas, s => s.AcceptAsync(vault.Id));
        return vault;
    }

    private async Task<VaultView> ActiveAsync()
    {
        var vault = await ReadyAsync();
        return await _harness.AsAsync(_admin, s => s.FinalizeAsync(vault.Id));
    }

    private Task<Vault> LoadAsync(Guid id) =>
        _harness.QueryAsync(db => db.Vaults.AsNoTracking().Include(v => v.Members).SingleAsync(v => v.Id == id));

    [Fact]
    public async Task Create_Saves_Audits_UsesDefaultThreshold()
    {
        var view = await CreateAsync();

        Assert.Equal((VaultStatus.Forming, 2, _admin, VaultsHarness.Now, (string?)null, (decimal?)null),
            (view.Status, view.Threshold, view.CreatedBy, view.CreatedAt, view.Iban, view.Balance));
        Assert.Equal(3, view.Members.Count);
        Assert.Equal(VaultRole.Admin, view.Members[0].Role);
        var stored = await LoadAsync(view.Id);
        Assert.Equal(3, stored.Members.Count);
        var audit = Assert.Single(_harness.Audit.Entries);
        Assert.Equal((_admin, "VAULT_CREATED", "Vault", view.Id.ToString()), (audit.UserId, audit.Action, audit.EntityType, audit.EntityId));
    }

    [Fact]
    public async Task Create_ExplicitThreshold_IsUsed()
    {
        Assert.Equal(3, (await CreateAsync(threshold: 3)).Threshold);
    }

    [Fact]
    public async Task Create_WithoutUser_IsUnauthenticated_NothingSaved()
    {
        await Assert.ThrowsAsync<VaultUnauthenticatedException>(() =>
            _harness.RunAsync<IVaultService, VaultView>(s => s.CreateAsync(new CreateVaultRequest("Fund", "EUR", [], null))));

        Assert.Equal(0, await _harness.QueryAsync(db => db.Vaults.CountAsync()));
    }

    [Fact]
    public async Task Invite_Accept_Decline_AreSavedAndAudited()
    {
        var vault = await CreateAsync();
        var jonas = Guid.NewGuid();

        await _harness.AsAsync(_admin, s => s.InviteAsync(vault.Id, jonas));
        await _harness.AsAsync(_laura, s => s.AcceptAsync(vault.Id));
        var view = await _harness.AsAsync(_tomas, s => s.DeclineAsync(vault.Id));

        Assert.Equal(MemberStatus.Declined, view.Members.Single(m => m.UserId == _tomas).Status);
        var stored = await LoadAsync(vault.Id);
        Assert.Equal((MemberStatus.Invited, MemberStatus.Active, MemberStatus.Declined),
            (stored.MemberOf(jonas)!.Status, stored.MemberOf(_laura)!.Status, stored.MemberOf(_tomas)!.Status));
        Assert.Equal(new[] { "VAULT_CREATED", "VAULT_MEMBER_INVITED", "VAULT_INVITATION_ACCEPTED", "VAULT_INVITATION_DECLINED" },
            _harness.Audit.Actions);
        Assert.Equal(new Guid?[] { _admin, _admin, _laura, _tomas }, _harness.Audit.Entries.Select(e => e.UserId));
    }

    [Fact]
    public async Task InviteByEmail_FindsTheVerifiedCustomer_AndInvitesThem()
    {
        var vault = await CreateAsync();
        var jonas = _harness.Directory.Add("jonas@example.com", "Jonas K.");

        var view = await _harness.AsAsync(_admin, s => s.InviteByEmailAsync(vault.Id, " Jonas@Example.com "));

        var member = Assert.Single(view.Members, m => m.UserId == jonas.UserId);
        Assert.Equal((MemberStatus.Invited, "Jonas K."), (member.Status, member.DisplayName));
        Assert.Contains(_harness.Audit.Entries, e => e.Action == "VAULT_MEMBER_INVITED");
    }

    [Theory]
    [InlineData("nobody@example.com", "There is no verified EuroGlobe customer with the e-mail nobody@example.com.")]
    [InlineData("  ", "Enter the e-mail of the person to invite.")]
    public async Task InviteByEmail_UnknownOrEmpty_IsAFieldError_AndNothingChanges(string email, string message)
    {
        var vault = await CreateAsync();

        var error = await Assert.ThrowsAsync<VaultValidationException>(() => _harness.AsAsync(_admin, s => s.InviteByEmailAsync(vault.Id, email)));

        Assert.Equal([message], error.Errors["email"]);
        Assert.Equal(3, (await LoadAsync(vault.Id)).Members.Count);
    }

    [Fact]
    public async Task InviteByEmail_ChecksTheRightsBeforeLookingUpTheEmail()
    {
        var vault = await CreateAsync();
        _harness.Directory.Add("jonas@example.com", "Jonas K.");

        // A member who isn't the admin, and someone outside the vault, can't use the invite to test e-mails (ADR-S008).
        await Assert.ThrowsAsync<VaultForbiddenException>(() => _harness.AsAsync(_laura, s => s.InviteByEmailAsync(vault.Id, "jonas@example.com")));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(Guid.NewGuid(), s => s.InviteByEmailAsync(vault.Id, "jonas@example.com")));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(_admin, s => s.InviteByEmailAsync(Guid.NewGuid(), "jonas@example.com")));

        Assert.Equal(0, _harness.Directory.Lookups);
    }

    [Fact]
    public async Task Create_ByEmail_InvitesTheCustomers_AndListsUnknownEmails()
    {
        var laura = _harness.Directory.Add("laura.m@euroglobe.lt", "Laura M.");
        var tomas = _harness.Directory.Add("tomas.v@euroglobe.lt", "Tomas V.");

        var view = await _harness.AsAsync(_admin, s => s.CreateAsync(
            new CreateVaultRequest("Flat Vilnius Rent", "EUR", null, null, ["laura.m@euroglobe.lt", "TOMAS.V@euroglobe.lt", " "])));

        var invited = view.Members.Where(m => m.Role == VaultRole.Member).ToList();
        Assert.Equal(new[] { laura.UserId, tomas.UserId }.Order(), invited.Select(m => m.UserId).Order());
        Assert.Equal(["Laura M.", "Tomas V."], invited.Select(m => m.DisplayName!).Order());

        var error = await Assert.ThrowsAsync<VaultValidationException>(() => _harness.AsAsync(_admin, s => s.CreateAsync(
            new CreateVaultRequest("Trip", "EUR", null, null, ["laura.m@euroglobe.lt", "ghost@example.com"]))));
        Assert.Equal(["There is no verified EuroGlobe customer with the e-mail ghost@example.com."], error.Errors["memberEmails"]);
        Assert.Equal(1, await _harness.QueryAsync(db => db.Vaults.CountAsync()));
    }

    [Fact]
    public async Task Views_ShowMemberNames_AndStillWorkWhenNamesCantBeRead()
    {
        _harness.Directory.Add("laura@example.com", "Laura M.", _laura);
        var vault = await CreateAsync();
        Assert.Equal("Laura M.", Assert.Single(vault.Members, m => m.UserId == _laura).DisplayName);

        _harness.Directory.NamesFail = true;
        var view = await _harness.AsAsync(_admin, s => s.GetAsync(vault.Id));

        Assert.Equal(3, view.Members.Count);
        Assert.All(view.Members, m => Assert.Null(m.DisplayName));
    }

    [Fact]
    public async Task Invite_ByMember_IsForbidden_AndNothingChanges()
    {
        var vault = await ReadyAsync();

        await Assert.ThrowsAsync<VaultForbiddenException>(() => _harness.AsAsync(_laura, s => s.InviteAsync(vault.Id, Guid.NewGuid())));

        Assert.Equal(3, (await LoadAsync(vault.Id)).Members.Count);
    }

    [Fact]
    public async Task Accept_ByStranger_Or_AfterDeclining_IsNotFound()
    {
        var vault = await CreateAsync();
        await _harness.AsAsync(_tomas, s => s.DeclineAsync(vault.Id));

        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(Guid.NewGuid(), s => s.AcceptAsync(vault.Id)));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(_tomas, s => s.AcceptAsync(vault.Id)));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(_admin, s => s.AcceptAsync(Guid.NewGuid())));
    }

    [Fact]
    public async Task Finalize_OpensGroupAccount_StoresIban_BecomesActive()
    {
        var vault = await ReadyAsync();

        var view = await _harness.AsAsync(_admin, s => s.FinalizeAsync(vault.Id));

        Assert.Equal(VaultStatus.Active, view.Status);
        Assert.True(Iban.IsValid(view.Iban));
        Assert.Equal((0m, 0m), (view.Balance!.Value, view.AvailableBalance!.Value));
        var stored = await LoadAsync(vault.Id);
        Assert.Equal((VaultStatus.Active, view.Iban), (stored.Status, stored.Iban));
        Assert.Equal(0m, await _harness.Gateway.Inner.GetBalanceAsync(stored.AccountId!.Value));
        Assert.Equal(1, _harness.Gateway.OpenCalls);
        Assert.Equal("VAULT_FINALIZED", _harness.Audit.Actions[^1]);
    }

    [Fact]
    public async Task Finalize_RuleFails_NoAccountIsOpened()
    {
        var vault = await CreateAsync();

        await Assert.ThrowsAsync<VaultRuleViolationException>(() => _harness.AsAsync(_admin, s => s.FinalizeAsync(vault.Id)));

        Assert.Equal(0, _harness.Gateway.OpenCalls);
        Assert.Equal(VaultStatus.Forming, (await LoadAsync(vault.Id)).Status);
    }

    [Fact]
    public async Task Finalize_GatewayFails_Is422_AndStaysForming()
    {
        var vault = await ReadyAsync();
        _harness.Gateway.Failing.Add("Open");

        var ex = await Assert.ThrowsAsync<VaultRuleViolationException>(() => _harness.AsAsync(_admin, s => s.FinalizeAsync(vault.Id)));

        Assert.Equal(VaultErrorCodes.VaultAccountUnavailable, ex.Code);
        Assert.IsType<VaultAccountException>(ex.InnerException);
        Assert.Equal(VaultStatus.Forming, (await LoadAsync(vault.Id)).Status);
    }

    [Fact]
    public async Task Finalize_TwiceAtTheSameTime_OpensOneAccount_AndTheOtherIsAConflict()
    {
        var vault = await ReadyAsync();
        _harness.CurrentUser.UserId = _admin;
        _harness.Gateway.OpenDelay = TimeSpan.FromMilliseconds(300);

        async Task<object> Attempt()
        {
            try
            {
                return await _harness.RunAsync<IVaultService, VaultView>(s => s.FinalizeAsync(vault.Id));
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        var results = await Task.WhenAll(Task.Run(Attempt), Task.Run(Attempt));

        Assert.Single(results, r => r is VaultView);
        Assert.Single(results, r => r is VaultConflictException);
        Assert.Equal(1, _harness.Gateway.OpenCalls);
    }

    [Fact]
    public async Task GetMine_ListsActiveAndInvited_NotDeclined_NewestFirst()
    {
        var first = await CreateAsync();
        _harness.Clock.Advance(TimeSpan.FromMinutes(5));
        var second = await CreateAsync();
        await _harness.AsAsync(_tomas, s => s.DeclineAsync(second.Id));
        var strangers = await _harness.AsAsync(Guid.NewGuid(), s => s.CreateAsync(new CreateVaultRequest("Other", "EUR", [], null)));

        var admins = await _harness.AsAsync(_admin, s => s.GetMyVaultsAsync());
        var lauras = await _harness.AsAsync(_laura, s => s.GetMyVaultsAsync());
        var tomases = await _harness.AsAsync(_tomas, s => s.GetMyVaultsAsync());

        Assert.Equal(new[] { second.Id, first.Id }, admins.Select(v => v.Id));
        Assert.Equal(new[] { second.Id, first.Id }, lauras.Select(v => v.Id));
        Assert.Equal(new[] { first.Id }, tomases.Select(v => v.Id));
        Assert.DoesNotContain(admins, v => v.Id == strangers.Id);
    }

    [Fact]
    public async Task Get_InvitedUserCanSee_StrangerAndDeclinedCannot()
    {
        var vault = await CreateAsync();
        await _harness.AsAsync(_tomas, s => s.DeclineAsync(vault.Id));

        Assert.Equal(vault.Id, (await _harness.AsAsync(_laura, s => s.GetAsync(vault.Id))).Id);
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(_tomas, s => s.GetAsync(vault.Id)));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(Guid.NewGuid(), s => s.GetAsync(vault.Id)));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.AsAsync(_admin, s => s.GetAsync(Guid.NewGuid())));
    }

    [Fact]
    public async Task Get_Active_ShowsGatewayBalances()
    {
        var vault = await ActiveAsync();
        var accountId = (await LoadAsync(vault.Id)).AccountId!.Value;
        await _harness.Gateway.Inner.DepositAsync(accountId, 1_850m);
        await _harness.Gateway.Inner.ReserveAsync(accountId, 900m);

        var view = await _harness.AsAsync(_laura, s => s.GetAsync(vault.Id));

        Assert.Equal((1_850m, 950m), (view.Balance!.Value, view.AvailableBalance!.Value));
    }

    [Fact]
    public async Task Get_GatewayCannotReadTheAccount_BalancesAreNull()
    {
        var vault = await ActiveAsync();
        _harness.Gateway.Failing.Add("Read");

        var view = await _harness.AsAsync(_admin, s => s.GetAsync(vault.Id));

        Assert.Equal(VaultStatus.Active, view.Status);
        Assert.Null(view.Balance);
        Assert.Null(view.AvailableBalance);
    }
}
