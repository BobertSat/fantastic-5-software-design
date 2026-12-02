using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EuroGlobe.Vaults.Persistence;

internal sealed class VaultsDbContext(DbContextOptions<VaultsDbContext> options) : DbContext(options)
{
    public const string Schema = "vaults";
    private const int EnumLength = 20;

    public DbSet<Vault> Vaults => Set<Vault>();

    public DbSet<VaultMember> VaultMembers => Set<VaultMember>();

    public DbSet<WithdrawalRequest> Withdrawals => Set<WithdrawalRequest>();

    public DbSet<WithdrawalApproval> WithdrawalApprovals => Set<WithdrawalApproval>();

    // Loads the vault with its members and holds a row lock on it until the transaction ends.
    public async Task<Vault?> LockVaultAsync(Guid vaultId, CancellationToken cancellationToken)
    {
        var locked = await Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM vaults.vaults WHERE id = {vaultId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return locked.Count == 0
            ? null
            : await Vaults.Include(v => v.Members).SingleAsync(v => v.Id == vaultId, cancellationToken);
    }

    // Loads the request with its votes and holds a row lock on it until the transaction ends, so two votes
    // (or a vote and the expiry job) on one request run one after the other and it is paid out at most once.
    public async Task<WithdrawalRequest?> LockWithdrawalAsync(Guid withdrawalId, CancellationToken cancellationToken)
    {
        var locked = await Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM vaults.withdrawal_requests WHERE id = {withdrawalId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return locked.Count == 0
            ? null
            : await Withdrawals.Include(w => w.Approvals).SingleAsync(w => w.Id == withdrawalId, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Vault>(ConfigureVault);
        modelBuilder.Entity<VaultMember>(ConfigureMember);
        modelBuilder.Entity<WithdrawalRequest>(ConfigureWithdrawal);
        modelBuilder.Entity<WithdrawalApproval>(ConfigureApproval);
    }

    private static void ConfigureVault(EntityTypeBuilder<Vault> v)
    {
        v.ToTable("vaults");
        v.HasKey(x => x.Id);
        v.Property(x => x.Id).ValueGeneratedNever();
        v.Property(x => x.Name).HasMaxLength(Vault.MaxNameLength);
        v.Property(x => x.Currency).HasColumnType("char(3)");
        v.Property(x => x.Status).HasConversion<string>().HasMaxLength(EnumLength);
        v.Property(x => x.Iban).HasMaxLength(Iban.MaxLength);
        v.HasIndex(x => x.Iban).IsUnique();
        v.Ignore(x => x.ActiveMemberCount);
        v.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.VaultId).OnDelete(DeleteBehavior.Cascade);
        v.Navigation(x => x.Members).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureMember(EntityTypeBuilder<VaultMember> m)
    {
        m.ToTable("vault_members");
        m.HasKey(x => new { x.VaultId, x.UserId });
        m.HasIndex(x => x.UserId);
        m.Property(x => x.Role).HasConversion<string>().HasMaxLength(EnumLength);
        m.Property(x => x.Status).HasConversion<string>().HasMaxLength(EnumLength);
    }

    private static void ConfigureWithdrawal(EntityTypeBuilder<WithdrawalRequest> w)
    {
        w.ToTable("withdrawal_requests");
        w.HasKey(x => x.Id);
        w.Property(x => x.Id).ValueGeneratedNever();
        w.HasOne<Vault>().WithMany().HasForeignKey(x => x.VaultId).OnDelete(DeleteBehavior.Restrict);
        w.HasIndex(x => x.VaultId);
        w.HasIndex(x => new { x.Status, x.ExpiresAt });
        w.Property(x => x.Amount).HasColumnType("numeric(19,2)");
        w.Property(x => x.ToIban).HasMaxLength(Iban.MaxLength);
        w.Property(x => x.Reason).HasMaxLength(WithdrawalRequest.MaxReasonLength);
        w.Property(x => x.Status).HasConversion<string>().HasMaxLength(EnumLength);
        w.Property(x => x.FailureReason).HasMaxLength(WithdrawalRequest.MaxFailureReasonLength);
        w.Ignore(x => x.ApprovalCount);
        w.HasMany(x => x.Approvals).WithOne().HasForeignKey(a => a.RequestId).OnDelete(DeleteBehavior.Cascade);
        w.Navigation(x => x.Approvals).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureApproval(EntityTypeBuilder<WithdrawalApproval> a)
    {
        a.ToTable("withdrawal_approvals");
        a.HasKey(x => new { x.RequestId, x.UserId });
        a.Property(x => x.Decision).HasConversion<string>().HasMaxLength(EnumLength);
    }
}
