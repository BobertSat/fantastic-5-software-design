using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Tests.Domain;

public sealed class VaultTests
{
    private const int MaxMembers = 10;
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly Guid Laura = Guid.NewGuid();
    private static readonly Guid Tomas = Guid.NewGuid();

    private static Vault NewVault(int threshold = 2, params Guid[] invitees) =>
        Vault.Create("Flat Vilnius Rent", "EUR", Admin, threshold, invitees.Length == 0 ? [Laura, Tomas] : invitees, MaxMembers, Now);

    private static Vault ThreeActive(int threshold = 2)
    {
        var vault = NewVault(threshold);
        vault.Accept(Laura, Now.AddMinutes(1));
        vault.Accept(Tomas, Now.AddMinutes(2));
        return vault;
    }

    [Fact]
    public void Create_CreatorIsActiveAdmin_InviteesInvited_Forming()
    {
        var vault = NewVault();

        Assert.NotEqual(Guid.Empty, vault.Id);
        Assert.Equal(("Flat Vilnius Rent", "EUR", Admin, 2, VaultStatus.Forming, Now), (vault.Name, vault.Currency, vault.CreatedBy, vault.Threshold, vault.Status, vault.CreatedAt));
        Assert.Null(vault.AccountId);
        Assert.Null(vault.Iban);
        var admin = vault.MemberOf(Admin)!;
        Assert.Equal((VaultRole.Admin, MemberStatus.Active, (DateTimeOffset?)Now), (admin.Role, admin.Status, admin.RespondedAt));
        Assert.All(new[] { Laura, Tomas }.Select(vault.MemberOf), m =>
            Assert.Equal((VaultRole.Member, MemberStatus.Invited, Now, (DateTimeOffset?)null), (m!.Role, m.Status, m.InvitedAt, m.RespondedAt)));
        Assert.All(vault.Members, m => Assert.Equal(vault.Id, m.VaultId));
        Assert.Equal(1, vault.ActiveMemberCount);
        Assert.True(vault.IsActiveMember(Admin));
        Assert.False(vault.IsActiveMember(Laura));
    }

    [Fact]
    public void Create_WithoutInvitees_IsAllowed_AndNameAndCurrencyAreNormalised()
    {
        var vault = Vault.Create("  Trip fund ", "eur", Admin, 2, null, MaxMembers, Now);

        Assert.Equal(("Trip fund", "EUR"), (vault.Name, vault.Currency));
        Assert.Single(vault.Members);
    }

    [Fact]
    public void Create_InvalidNameCurrencyOrThreshold_ReportsEveryField()
    {
        var ex = Assert.Throws<VaultValidationException>(() =>
            Vault.Create(" ", "USD", Admin, 1, [Laura], MaxMembers, Now));

        Assert.Equal(VaultErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(new[] { "currency", "name", "threshold" }, ex.Errors.Keys.Order());
    }

    [Theory]
    [InlineData(101)]
    [InlineData(0)]
    public void Create_NameTooLongOrEmpty_Is400(int length)
    {
        var ex = Assert.Throws<VaultValidationException>(() =>
            Vault.Create(new string('x', length), "EUR", Admin, 2, [], MaxMembers, Now));

        Assert.Equal(new[] { "name" }, ex.Errors.Keys);
    }

    [Fact]
    public void Create_ThresholdAboveMaxMembers_Is400()
    {
        var ex = Assert.Throws<VaultValidationException>(() => NewVault(threshold: MaxMembers + 1));

        Assert.Equal(new[] { "threshold" }, ex.Errors.Keys);
    }

    [Fact]
    public void Create_CreatorInInvitees_Or_DuplicateInvitee_Or_EmptyId_Is400()
    {
        var ex = Assert.Throws<VaultValidationException>(() =>
            Vault.Create("Fund", "EUR", Admin, 2, [Admin, Laura, Laura, Guid.Empty], MaxMembers, Now));

        Assert.Equal(3, ex.Errors["members"].Length);
    }

    [Fact]
    public void Create_EmptyCreator_Throws()
    {
        Assert.Throws<ArgumentException>(() => Vault.Create("Fund", "EUR", Guid.Empty, 2, [], MaxMembers, Now));
    }

    [Fact]
    public void Create_TooManyMembers_IsMaxMembersReached()
    {
        var invitees = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();

        var ex = Assert.Throws<VaultRuleViolationException>(() => Vault.Create("Fund", "EUR", Admin, 2, invitees, 3, Now));

        Assert.Equal(VaultErrorCodes.MaxMembersReached, ex.Code);
    }

    [Fact]
    public void Invite_ByAdmin_AddsInvited()
    {
        var vault = NewVault();
        var jonas = Guid.NewGuid();

        vault.Invite(Admin, jonas, MaxMembers, Now.AddHours(1));

        var member = vault.MemberOf(jonas)!;
        Assert.Equal((VaultRole.Member, MemberStatus.Invited, Now.AddHours(1)), (member.Role, member.Status, member.InvitedAt));
    }

    [Fact]
    public void Invite_ByMember_IsNotVaultAdmin()
    {
        var vault = ThreeActive();

        var ex = Assert.Throws<VaultForbiddenException>(() => vault.Invite(Laura, Guid.NewGuid(), MaxMembers, Now));

        Assert.Equal(VaultErrorCodes.NotVaultAdmin, ex.Code);
    }

    [Fact]
    public void Invite_ByInvitedUser_IsNotVaultAdmin_ByStrangerOrDeclined_IsNotFound()
    {
        var vault = NewVault();
        vault.Decline(Tomas, Now);

        Assert.Throws<VaultForbiddenException>(() => vault.Invite(Laura, Guid.NewGuid(), MaxMembers, Now));
        Assert.Throws<VaultNotFoundException>(() => vault.Invite(Tomas, Guid.NewGuid(), MaxMembers, Now));
        Assert.Throws<VaultNotFoundException>(() => vault.Invite(Guid.NewGuid(), Guid.NewGuid(), MaxMembers, Now));
    }

    [Fact]
    public void IsVisibleTo_ActiveAndInvited_NotDeclinedOrStrangers()
    {
        var vault = NewVault();
        vault.Decline(Tomas, Now);

        Assert.True(vault.IsVisibleTo(Admin));
        Assert.True(vault.IsVisibleTo(Laura));
        Assert.False(vault.IsVisibleTo(Tomas));
        Assert.False(vault.IsVisibleTo(Guid.NewGuid()));
    }

    [Fact]
    public void Invite_EmptyUser_Is400()
    {
        Assert.Throws<VaultValidationException>(() => NewVault().Invite(Admin, Guid.Empty, MaxMembers, Now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invite_AlreadyInvitedOrActive_IsAlreadyMember(bool accepted)
    {
        var vault = NewVault();
        if (accepted)
        {
            vault.Accept(Laura, Now);
        }

        var ex = Assert.Throws<VaultConflictException>(() => vault.Invite(Admin, Laura, MaxMembers, Now));

        Assert.Equal(VaultErrorCodes.AlreadyMember, ex.Code);
    }

    [Fact]
    public void Invite_DeclinedUser_CanBeInvitedAgain()
    {
        var vault = NewVault();
        vault.Decline(Laura, Now.AddMinutes(1));

        vault.Invite(Admin, Laura, MaxMembers, Now.AddMinutes(2));

        var member = vault.MemberOf(Laura)!;
        Assert.Equal((MemberStatus.Invited, Now.AddMinutes(2), (DateTimeOffset?)null), (member.Status, member.InvitedAt, member.RespondedAt));
        Assert.Equal(3, vault.Members.Count);
    }

    [Fact]
    public void Invite_AtMaxMembers_IsRejected_DeclinedDoNotCount()
    {
        var vault = Vault.Create("Fund", "EUR", Admin, 2, [Laura, Tomas], 3, Now);

        Assert.Throws<VaultRuleViolationException>(() => vault.Invite(Admin, Guid.NewGuid(), 3, Now));

        vault.Decline(Tomas, Now);
        vault.Invite(Admin, Guid.NewGuid(), 3, Now);
        Assert.Equal(4, vault.Members.Count);
    }

    [Fact]
    public void Invite_WhenActive_IsInvalidState()
    {
        var vault = ThreeActive();
        vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now);

        var ex = Assert.Throws<VaultConflictException>(() => vault.Invite(Admin, Guid.NewGuid(), MaxMembers, Now));

        Assert.Equal(VaultErrorCodes.InvalidVaultState, ex.Code);
    }

    [Fact]
    public void Accept_OwnInvitation_BecomesActive_WithRespondedAt()
    {
        var vault = NewVault();

        vault.Accept(Laura, Now.AddMinutes(5));

        var member = vault.MemberOf(Laura)!;
        Assert.Equal((MemberStatus.Active, (DateTimeOffset?)Now.AddMinutes(5)), (member.Status, member.RespondedAt));
        Assert.True(vault.IsActiveMember(Laura));
    }

    [Fact]
    public void Decline_OwnInvitation_BecomesDeclined()
    {
        var vault = NewVault();

        vault.Decline(Laura, Now.AddMinutes(5));

        Assert.Equal(MemberStatus.Declined, vault.MemberOf(Laura)!.Status);
        Assert.Equal(1, vault.ActiveMemberCount);
    }

    [Fact]
    public void Accept_NotInvited_IsNotFound()
    {
        Assert.Throws<VaultNotFoundException>(() => NewVault().Accept(Guid.NewGuid(), Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Accept_Twice_Or_AfterDecline_IsInvitationNotOpen(bool acceptedFirst)
    {
        var vault = NewVault();
        if (acceptedFirst)
        {
            vault.Accept(Laura, Now);
        }
        else
        {
            vault.Decline(Laura, Now);
        }

        var ex = Assert.Throws<VaultConflictException>(() => vault.Accept(Laura, Now));

        Assert.Equal(VaultErrorCodes.InvitationNotOpen, ex.Code);
    }

    [Fact]
    public void Accept_And_Decline_WhenActive_IsInvalidState()
    {
        var vault = NewVault(invitees: [Laura, Tomas, Guid.NewGuid()]);
        var late = vault.Members[^1].UserId;
        vault.Accept(Laura, Now);
        vault.Accept(Tomas, Now);
        vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now);

        Assert.Equal(VaultErrorCodes.InvalidVaultState, Assert.Throws<VaultConflictException>(() => vault.Accept(late, Now)).Code);
        Assert.Equal(VaultErrorCodes.InvalidVaultState, Assert.Throws<VaultConflictException>(() => vault.Decline(late, Now)).Code);
    }

    [Fact]
    public void Finalize_ThreeActive_BecomesActive_StoresAccount_DeclinesOpenInvitations()
    {
        var pending = Guid.NewGuid();
        var vault = NewVault(invitees: [Laura, Tomas, pending]);
        vault.Accept(Laura, Now);
        vault.Accept(Tomas, Now);
        var account = Guid.NewGuid();

        vault.Finalize(Admin, account, "LT121000011101001000", Now.AddHours(1));

        Assert.Equal((VaultStatus.Active, (Guid?)account, "LT121000011101001000"), (vault.Status, vault.AccountId, vault.Iban));
        var closed = vault.MemberOf(pending)!;
        Assert.Equal((MemberStatus.Declined, (DateTimeOffset?)Now.AddHours(1)), (closed.Status, closed.RespondedAt));
        Assert.Equal(3, vault.ActiveMemberCount);
    }

    [Fact]
    public void Finalize_TwoActive_IsNotEnoughMembers()
    {
        var vault = NewVault();
        vault.Accept(Laura, Now);

        var ex = Assert.Throws<VaultRuleViolationException>(() => vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now));

        Assert.Equal(VaultErrorCodes.NotEnoughMembers, ex.Code);
        Assert.Equal(VaultStatus.Forming, vault.Status);
    }

    [Fact]
    public void Finalize_ThresholdAboveActiveCount_IsThresholdTooHigh()
    {
        var vault = ThreeActive(threshold: 4);

        var ex = Assert.Throws<VaultRuleViolationException>(() => vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now));

        Assert.Equal(VaultErrorCodes.ThresholdTooHigh, ex.Code);
    }

    [Fact]
    public void Finalize_ThresholdEqualToActiveCount_IsAllowed()
    {
        var vault = ThreeActive(threshold: 3);

        vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now);

        Assert.Equal(VaultStatus.Active, vault.Status);
    }

    [Fact]
    public void Finalize_ByMember_IsNotVaultAdmin()
    {
        var vault = ThreeActive();

        Assert.Throws<VaultForbiddenException>(() => vault.Finalize(Laura, Guid.NewGuid(), "LT000000000000000000", Now));
    }

    [Fact]
    public void Finalize_Twice_IsInvalidState()
    {
        var vault = ThreeActive();
        vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now);

        var ex = Assert.Throws<VaultConflictException>(() => vault.Finalize(Admin, Guid.NewGuid(), "LT000000000000000000", Now));

        Assert.Equal(VaultErrorCodes.InvalidVaultState, ex.Code);
    }

    [Fact]
    public void Finalize_WithoutAccount_Throws()
    {
        var vault = ThreeActive();

        Assert.Throws<ArgumentException>(() => vault.Finalize(Admin, Guid.Empty, "LT000000000000000000", Now));
        Assert.Throws<ArgumentException>(() => vault.Finalize(Admin, Guid.NewGuid(), " ", Now));
        Assert.Equal(VaultStatus.Forming, vault.Status);
    }

    [Fact]
    public void EnsureCanFinalize_ChecksTheSameRulesWithoutChanging()
    {
        var notReady = NewVault();
        var ready = ThreeActive();

        Assert.Throws<VaultRuleViolationException>(() => notReady.EnsureCanFinalize(Admin));
        ready.EnsureCanFinalize(Admin);

        Assert.Equal((VaultStatus.Forming, (Guid?)null), (ready.Status, ready.AccountId));
    }
}
