using EuroGlobe.Leasing.Domain;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Leasing.Persistence;

internal sealed class LeasingDbContext(DbContextOptions<LeasingDbContext> options) : DbContext(options)
{
    public const string Schema = "leasing";

    public DbSet<LeasingContract> Contracts => Set<LeasingContract>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Vehicle>(vehicle =>
        {
            vehicle.ToTable("vehicles");
            vehicle.HasKey(v => v.Id);
            vehicle.Property(v => v.Id).ValueGeneratedNever();
            vehicle.Property(v => v.Model).HasMaxLength(100);
            vehicle.Property(v => v.Vin).HasMaxLength(17);
            vehicle.HasIndex(v => v.Vin).IsUnique();
            vehicle.Property(v => v.Price).HasPrecision(19, 2);
            vehicle.Property(v => v.DealerName).HasMaxLength(100);
            vehicle.HasData(VehicleSeed.All);
        });

        modelBuilder.Entity<LeasingContract>(contract =>
        {
            contract.ToTable("leasing_contracts");
            contract.HasKey(c => c.Id);
            contract.Property(c => c.Id).ValueGeneratedNever();
            contract.Property(c => c.VehiclePrice).HasPrecision(19, 2);
            contract.Property(c => c.DownPayment).HasPrecision(19, 2);
            contract.Property(c => c.ResidualValue).HasPrecision(19, 2);
            contract.Property(c => c.InsuranceMonthlyPrice).HasPrecision(19, 2);
            contract.Property(c => c.MonthlyFee).HasPrecision(19, 2);
            contract.Property(c => c.State).HasConversion<string>().HasMaxLength(16);
            contract.Property(c => c.BaseInsurance).HasConversion<string>().HasMaxLength(16);
            contract.Property(c => c.RejectionReason).HasMaxLength(500);
            contract.Ignore(c => c.IsFullyPaid);
            contract.HasOne<Vehicle>().WithMany().HasForeignKey(c => c.VehicleId).OnDelete(DeleteBehavior.Restrict);

            // The billing job's query: active contracts due on or before a date (ADR-L005).
            contract.HasIndex(c => new { c.State, c.NextBillingDate });
            contract.HasIndex(c => c.UserId);
        });
    }
}
