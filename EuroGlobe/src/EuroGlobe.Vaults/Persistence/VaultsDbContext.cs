using EuroGlobe.Vaults.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EuroGlobe.Vaults.Persistence;

internal sealed class VaultsDbContext(DbContextOptions<VaultsDbContext> options) : DbContext(options)
{
    public const string Schema = "vaults";
    private const int EnumLength = 20;

    public DbSet<Vault> Vaults => Set<Vault>();

    public DbSet<VaultMember> VaultMembers => Set<VaultMember>();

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Vault>(ConfigureVault);
        modelBuilder.Entity<VaultMember>(ConfigureMember);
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
}
