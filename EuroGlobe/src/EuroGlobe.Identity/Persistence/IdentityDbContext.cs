using EuroGlobe.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EuroGlobe.Identity.Persistence;

/// <summary>The identity module's own DbContext in the <c>identity</c> schema (ADR-M001).</summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public const string Schema = "identity";

    // Fig. 15: legal_type and kyc_status are VARCHAR(16), personal_code VARCHAR(32).
    private const int EnumLength = 16;

    public DbSet<User> Users => Set<User>();

    public DbSet<KycRecord> KycRecords => Set<KycRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<User>(ConfigureUser);
        modelBuilder.Entity<KycRecord>(ConfigureKycRecord);
    }

    private static void ConfigureUser(EntityTypeBuilder<User> u)
    {
        u.ToTable("users");
        u.HasKey(x => x.Id);
        u.Property(x => x.Id).ValueGeneratedNever();
        u.Property(x => x.Email).HasMaxLength(255);
        u.HasIndex(x => x.Email).IsUnique();
        u.Property(x => x.PasswordHash).HasMaxLength(255);
        u.Property(x => x.FullName).HasMaxLength(200);
        u.Property(x => x.LegalType).HasConversion<string>().HasMaxLength(EnumLength);
        u.Property(x => x.KycStatus).HasConversion<string>().HasMaxLength(EnumLength);
        u.Property(x => x.PersonalCode).HasMaxLength(32);
        u.Property(x => x.Country).HasMaxLength(2);
        u.Property(x => x.Phone).HasMaxLength(30);
        u.Property(x => x.Address).HasMaxLength(200);
        u.Property(x => x.TwoFactorSecret).HasMaxLength(64);
        u.Property(x => x.Version).IsRowVersion(); // Npgsql maps this to the xmin system column
    }

    private static void ConfigureKycRecord(EntityTypeBuilder<KycRecord> k)
    {
        k.ToTable("kyc_records");
        k.HasKey(x => x.Id);
        k.Property(x => x.Id).ValueGeneratedNever();
        k.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        k.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(20);
        k.Property(x => x.DocumentNumber).HasMaxLength(50);
        k.Property(x => x.Details).HasColumnType("jsonb");
        k.Property(x => x.RejectionReasons).HasColumnType("text[]");
    }
}
