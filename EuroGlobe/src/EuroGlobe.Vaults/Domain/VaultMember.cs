namespace EuroGlobe.Vaults.Domain;

public sealed class VaultMember
{
    private VaultMember()
    {
    }

    internal VaultMember(Guid vaultId, Guid userId, VaultRole role, MemberStatus status, DateTimeOffset invitedAt, DateTimeOffset? respondedAt)
    {
        VaultId = vaultId;
        UserId = userId;
        Role = role;
        Status = status;
        InvitedAt = invitedAt;
        RespondedAt = respondedAt;
    }

    public Guid VaultId { get; private set; }

    public Guid UserId { get; private set; }

    public VaultRole Role { get; private set; }

    public MemberStatus Status { get; private set; }

    public DateTimeOffset InvitedAt { get; private set; }

    public DateTimeOffset? RespondedAt { get; private set; }

    internal void Respond(MemberStatus status, DateTimeOffset now)
    {
        Status = status;
        RespondedAt = now;
    }

    internal void Reinvite(DateTimeOffset now)
    {
        Status = MemberStatus.Invited;
        InvitedAt = now;
        RespondedAt = null;
    }
}
