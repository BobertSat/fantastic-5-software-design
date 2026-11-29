using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Leasing.Persistence;

internal sealed class LeasingDbContext(DbContextOptions<LeasingDbContext> options) : DbContext(options)
{
    public const string Schema = "leasing";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
    }
}
