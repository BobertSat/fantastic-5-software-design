using EuroGlobe.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Accounts.Persistence;

// The accounts module's own DbContext in the "accounts" schema (ADR-M001, ADR-A002).
internal sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public const string Schema = "accounts";

    public const string LastLedgerSequence = "LastLedgerSequence";
    public const string Sequence = "Sequence";

    private const string Money = "numeric(19,2)";

    public DbSet<IndividualAccount> Accounts => Set<IndividualAccount>();

    public DbSet<Transaction> Transactions => Set<Transaction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<IndividualAccount>(a =>
        {
            a.ToTable("accounts");
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.HasIndex(x => x.OwnerId);
            a.HasIndex(x => x.Iban).IsUnique();
            a.Property(x => x.Iban).HasMaxLength(34);
            a.Property(x => x.Currency).HasMaxLength(3);
            a.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            a.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            a.Property(x => x.Balance).HasColumnType(Money);
            a.Property(x => x.ReservedAmount).HasColumnType(Money);
            a.Property(x => x.MonthlyFee).HasColumnType(Money);
            a.Property<long>(LastLedgerSequence);
            a.Property<uint>("Version").IsRowVersion(); // Npgsql maps this to the xmin system column
        });

        modelBuilder.Entity<Transaction>(t =>
        {
            t.ToTable("transactions");
            t.HasKey(x => x.Id);
            t.Property(x => x.Id).ValueGeneratedNever();
            // 1, 2, 3… per account, in writing order (set by EfTransactionRepository).
            t.Property<long>(Sequence);
            t.HasIndex(nameof(Transaction.AccountId), Sequence).IsUnique();
            t.HasIndex(x => new { x.AccountId, x.Reference });
            t.HasOne<IndividualAccount>().WithMany().HasForeignKey(x => x.AccountId);
            t.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            t.Property(x => x.Amount).HasColumnType(Money);
            t.Property(x => x.Currency).HasMaxLength(3);
            t.Property(x => x.Description).HasMaxLength(500);
            t.Property(x => x.CounterpartyIban).HasMaxLength(34);
        });
    }
}
