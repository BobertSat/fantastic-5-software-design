using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Leasing.Persistence;

/// <summary>The leasing module's own DbContext, in its own <c>leasing</c> schema (ADR-M001).</summary>
internal sealed class LeasingDbContext(DbContextOptions<LeasingDbContext> options) : DbContext(options)
{
    public const string Schema = "leasing";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
    }
}
