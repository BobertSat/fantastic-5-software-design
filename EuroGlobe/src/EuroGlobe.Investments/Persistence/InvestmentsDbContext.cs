using EuroGlobe.Investments.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EuroGlobe.Investments.Persistence;

// The investments module's own DbContext in the "investments" schema (ADR-M001, ADR-I004).
internal sealed class InvestmentsDbContext(DbContextOptions<InvestmentsDbContext> options) : DbContext(options)
{
    public const string Schema = "investments";

    // Euro amounts (cost, order amount, portfolio value) like every other module.
    private const string Money = "numeric(19,2)";

    // Asset prices in EUR: a converted USD price has more than 2 decimals.
    private const string Price = "numeric(19,8)";

    // Fractional units: 0.60 EUR of Bitcoin is about 0.0000070000 BTC (InvestmentOrder rounds to 10 decimals).
    private const string Units = "numeric(28,10)";

    private const int SymbolLength = 10;
    private const int EnumLength = 20;
    private const int SourceLength = 50;

    public DbSet<InvestmentPortfolio> Portfolios => Set<InvestmentPortfolio>();

    public DbSet<Holding> Holdings => Set<Holding>();

    public DbSet<InvestmentOrder> Orders => Set<InvestmentOrder>();

    public DbSet<RoundUpSettings> RoundUpSettings => Set<RoundUpSettings>();

    public DbSet<PortfolioSnapshot> Snapshots => Set<PortfolioSnapshot>();

    public DbSet<PriceQuote> PriceQuotes => Set<PriceQuote>();

    public DbSet<RoundUpReceipt> RoundUpReceipts => Set<RoundUpReceipt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<InvestmentPortfolio>(ConfigurePortfolio);
        modelBuilder.Entity<Holding>(ConfigureHolding);
        modelBuilder.Entity<InvestmentOrder>(ConfigureOrder);
        modelBuilder.Entity<RoundUpSettings>(ConfigureRoundUpSettings);
        modelBuilder.Entity<PortfolioSnapshot>(ConfigureSnapshot);
        modelBuilder.Entity<PriceQuote>(ConfigurePriceQuote);
        modelBuilder.Entity<RoundUpReceipt>(ConfigureRoundUpReceipt);
    }

    private static void ConfigureRoundUpReceipt(EntityTypeBuilder<RoundUpReceipt> r)
    {
        r.ToTable("round_up_receipts");
        // The payment's transaction id: inserting the same payment twice fails, so it is charged at most once (ADR-I006).
        r.HasKey(x => x.TransactionId);
        r.Property(x => x.TransactionId).ValueGeneratedNever();
        r.HasIndex(x => new { x.UserId, x.CreatedAt });
        // "Charged but not invested" receipts are looked up to finish them later.
        r.HasIndex(x => x.Status);
        r.Property(x => x.RoundedAmountEur).HasColumnType(Money);
        r.Property(x => x.AmountEur).HasColumnType(Money);
        r.Property(x => x.Status).HasConversion<string>().HasMaxLength(EnumLength);
        r.Property(x => x.ReasonCode).HasMaxLength(RoundUpReceipt.MaxCodeLength);
    }

    private static void ConfigurePortfolio(EntityTypeBuilder<InvestmentPortfolio> p)
    {
        p.ToTable("portfolios");
        p.HasKey(x => x.Id);
        p.Property(x => x.Id).ValueGeneratedNever();
        // One portfolio per user.
        p.HasIndex(x => x.UserId).IsUnique();
        p.HasMany(x => x.Holdings).WithOne().HasForeignKey("PortfolioId").IsRequired().OnDelete(DeleteBehavior.Cascade);
        p.Navigation(x => x.Holdings).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureHolding(EntityTypeBuilder<Holding> h)
    {
        h.ToTable("holdings");
        h.HasKey(x => x.Id);
        h.Property(x => x.Id).ValueGeneratedNever();
        // One holding per asset in a portfolio: two round-ups that both create the first BTC holding can't both win.
        h.HasIndex("PortfolioId", nameof(Holding.AssetSymbol)).IsUnique();
        h.Property(x => x.AssetSymbol).HasMaxLength(SymbolLength);
        h.Property(x => x.Units).HasColumnType(Units);
        h.Property(x => x.CostBasisEur).HasColumnType(Money);
        // Two round-ups that update the same holding at once: the second save fails instead of losing units.
        h.Property<uint>("Version").IsRowVersion(); // Npgsql maps this to the xmin system column
    }

    private static void ConfigureOrder(EntityTypeBuilder<InvestmentOrder> o)
    {
        o.ToTable("orders");
        o.HasKey(x => x.Id);
        o.Property(x => x.Id).ValueGeneratedNever();
        o.HasIndex(x => new { x.UserId, x.ExecutedAt });
        // A replayed PaymentCompleted can't buy the same asset twice (PostgreSQL treats NULLs as distinct,
        // so manual orders without a transaction are not affected).
        o.HasIndex(x => new { x.SourceTransactionId, x.AssetSymbol }).IsUnique();
        o.Property(x => x.AssetSymbol).HasMaxLength(SymbolLength);
        o.Property(x => x.AmountEur).HasColumnType(Money);
        o.Property(x => x.PriceEur).HasColumnType(Price);
        o.Property(x => x.Units).HasColumnType(Units);
        o.Property(x => x.Source).HasConversion<string>().HasMaxLength(EnumLength);
        // ADR-I010; the migration marks the orders saved before selling existed as buys.
        o.Property(x => x.Side).HasConversion<string>().HasMaxLength(EnumLength);
    }

    private static void ConfigureRoundUpSettings(EntityTypeBuilder<RoundUpSettings> s)
    {
        s.ToTable("round_up_settings");
        // One row per user, not per card (ADR-I004).
        s.HasKey(x => x.UserId);
        s.Property(x => x.UserId).ValueGeneratedNever();
        // The allocation list is always read and replaced as a whole, so it is one jsonb column, not a table.
        s.OwnsMany(x => x.Allocations, a =>
        {
            a.ToJson("allocations");
            a.Property(x => x.AssetSymbol).HasJsonPropertyName("asset");
            a.Property(x => x.Percent).HasJsonPropertyName("percent");
        });
        s.Navigation(x => x.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureSnapshot(EntityTypeBuilder<PortfolioSnapshot> s)
    {
        s.ToTable("portfolio_snapshots");
        s.HasKey(x => x.Id);
        s.Property(x => x.Id).ValueGeneratedNever();
        // One snapshot per user and day (the daily job can be re-run safely).
        s.HasIndex(x => new { x.UserId, x.Date }).IsUnique();
        s.Property(x => x.ValueEur).HasColumnType(Money);
        s.Property(x => x.InvestedEur).HasColumnType(Money);
        s.Property(x => x.NetInvestedEur).HasColumnType(Money);
    }

    private static void ConfigurePriceQuote(EntityTypeBuilder<PriceQuote> q)
    {
        q.ToTable("price_quotes");
        q.HasKey(x => x.Id);
        q.Property(x => x.Id).ValueGeneratedNever();
        // The fallback reads the newest quote of one asset (ADR-I003).
        q.HasIndex(x => new { x.AssetSymbol, x.FetchedAt });
        q.Property(x => x.AssetSymbol).HasMaxLength(SymbolLength);
        q.Property(x => x.PriceEur).HasColumnType(Price);
        q.Property(x => x.Source).HasMaxLength(SourceLength);
    }
}
