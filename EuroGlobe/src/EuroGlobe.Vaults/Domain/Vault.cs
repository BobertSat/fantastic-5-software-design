namespace EuroGlobe.Vaults.Domain;

/// <summary>
/// A shared multi-signature vault (spec §4.3, SCR-15/16): its members, approval threshold and group account.
/// Every change goes through a guarded method; an illegal one throws (ADR-V001).
/// </summary>
public sealed class Vault
{
    public const int MinActiveMembers = 3;
    public const int MinThreshold = 2;
    public const int MaxNameLength = 100;
    public const string SupportedCurrency = "EUR";

    private readonly List<VaultMember> _members = [];

    private Vault()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = "";

    public string Currency { get; private set; } = "";

    public Guid CreatedBy { get; private set; }

    public int Threshold { get; private set; }

    public VaultStatus Status { get; private set; }

    public Guid? AccountId { get; private set; }

    public string? Iban { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<VaultMember> Members => _members;

    public int ActiveMemberCount => _members.Count(m => m.Status == MemberStatus.Active);

    public static Vault Create(
        string? name,
        string? currency,
        Guid createdBy,
        int threshold,
        IEnumerable<Guid>? invitees,
        int maxMembers,
        DateTimeOffset now)
    {
        if (createdBy == Guid.Empty)
        {
            throw new ArgumentException("The creator must be a user.", nameof(createdBy));
        }

        var members = invitees?.ToList() ?? [];
        var errors = new Dictionary<string, List<string>>();
        void Error(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                errors[field] = list = [];
            }

            list.Add(message);
        }

        var trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName) || trimmedName.Length > MaxNameLength)
        {
            Error("name", $"Must be 1 to {MaxNameLength} characters.");
        }

        if (!string.Equals(currency?.Trim(), SupportedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            Error("currency", $"Only {SupportedCurrency} vaults are supported.");
        }

        if (members.Contains(Guid.Empty))
        {
            Error("members", "Every member must be a user id.");
        }

        if (members.Contains(createdBy))
        {
            Error("members", "Don't list yourself: the creator is added as the admin.");
        }

        if (members.Distinct().Count() != members.Count)
        {
            Error("members", "Each member may be listed only once.");
        }

        if (threshold < MinThreshold || threshold > maxMembers)
        {
            Error("threshold", $"Must be between {MinThreshold} and {maxMembers}.");
        }

        if (errors.Count > 0)
        {
            throw new VaultValidationException(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }

        if (members.Count + 1 > maxMembers)
        {
            throw MaxMembersReached(maxMembers);
        }

        var vault = new Vault
        {
            Id = Guid.CreateVersion7(),
            Name = trimmedName!,
            Currency = SupportedCurrency,
            CreatedBy = createdBy,
            Threshold = threshold,
            Status = VaultStatus.Forming,
            CreatedAt = now,
        };
        vault._members.Add(new VaultMember(vault.Id, createdBy, VaultRole.Admin, MemberStatus.Active, now, now));
        foreach (var userId in members)
        {
            vault._members.Add(new VaultMember(vault.Id, userId, VaultRole.Member, MemberStatus.Invited, now, null));
        }

        return vault;
    }

    public VaultMember? MemberOf(Guid userId) => _members.FirstOrDefault(m => m.UserId == userId);

    public bool IsActiveMember(Guid userId) => MemberOf(userId)?.Status == MemberStatus.Active;

    // Active members and open invitations can see the vault; anyone else gets 404.
    public bool IsVisibleTo(Guid userId) => MemberOf(userId) is { Status: not MemberStatus.Declined };

    public void Invite(Guid actorId, Guid userId, int maxMembers, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw VaultValidationException.For("userId", "Must be a user id.");
        }

        EnsureCanInvite(actorId);

        var existing = MemberOf(userId);
        if (existing is not null && existing.Status != MemberStatus.Declined)
        {
            throw new VaultConflictException(VaultErrorCodes.AlreadyMember, "This user is already invited or a member.");
        }

        if (_members.Count(m => m.Status != MemberStatus.Declined) + 1 > maxMembers)
        {
            throw MaxMembersReached(maxMembers);
        }

        if (existing is null)
        {
            _members.Add(new VaultMember(Id, userId, VaultRole.Member, MemberStatus.Invited, now, null));
        }
        else
        {
            existing.Reinvite(now);
        }
    }

    // Also checked before an invitation by e-mail looks the person up, so only the admin of a forming vault learns
    // whether an e-mail belongs to a customer (ADR-S008).
    public void EnsureCanInvite(Guid actorId)
    {
        RequireAdmin(actorId, "invite members");
        RequireForming("invite members to");
    }

    public void Accept(Guid userId, DateTimeOffset now) => Respond(userId, MemberStatus.Active, now);

    public void Decline(Guid userId, DateTimeOffset now) => Respond(userId, MemberStatus.Declined, now);

    public void EnsureCanFinalize(Guid actorId)
    {
        RequireAdmin(actorId, "finalize the vault");
        RequireForming("finalize");

        if (ActiveMemberCount < MinActiveMembers)
        {
            throw new VaultRuleViolationException(VaultErrorCodes.NotEnoughMembers,
                $"A vault needs at least {MinActiveMembers} members who accepted; it has {ActiveMemberCount}.");
        }

        if (Threshold > ActiveMemberCount)
        {
            throw new VaultRuleViolationException(VaultErrorCodes.ThresholdTooHigh,
                $"The threshold ({Threshold}) is higher than the number of members who accepted ({ActiveMemberCount}).");
        }
    }

    public void Finalize(Guid actorId, Guid accountId, string iban, DateTimeOffset now)
    {
        EnsureCanFinalize(actorId);
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("The group account must exist.", nameof(accountId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(iban);

        Status = VaultStatus.Active;
        AccountId = accountId;
        Iban = iban;

        // Nobody can join an active vault, so unanswered invitations are closed.
        foreach (var member in _members.Where(m => m.Status == MemberStatus.Invited))
        {
            member.Respond(MemberStatus.Declined, now);
        }
    }

    private void Respond(Guid userId, MemberStatus answer, DateTimeOffset now)
    {
        var member = MemberOf(userId) ?? throw VaultNotFoundException.Vault(Id);
        RequireForming(answer == MemberStatus.Active ? "accept an invitation to" : "decline an invitation to");
        if (member.Status != MemberStatus.Invited)
        {
            throw new VaultConflictException(VaultErrorCodes.InvitationNotOpen, $"There is no open invitation; you are {member.Status}.");
        }

        member.Respond(answer, now);
    }

    private void RequireAdmin(Guid actorId, string action)
    {
        // Someone who can't see the vault gets 404, so its existence isn't revealed (ADR-V002).
        var actor = MemberOf(actorId);
        if (actor is null || actor.Status == MemberStatus.Declined)
        {
            throw VaultNotFoundException.Vault(Id);
        }

        if (actor.Role != VaultRole.Admin)
        {
            throw new VaultForbiddenException(VaultErrorCodes.NotVaultAdmin, $"Only the vault admin can {action}.");
        }
    }

    private void RequireForming(string action)
    {
        if (Status != VaultStatus.Forming)
        {
            throw new VaultConflictException(VaultErrorCodes.InvalidVaultState, $"Cannot {action} a vault that is {Status}.");
        }
    }

    private static VaultRuleViolationException MaxMembersReached(int maxMembers) =>
        new(VaultErrorCodes.MaxMembersReached, $"A vault can have at most {maxMembers} members.");
}
