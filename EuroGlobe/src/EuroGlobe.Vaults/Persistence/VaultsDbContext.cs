using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Vaults.Persistence;

internal sealed class VaultsDbContext(DbContextOptions<VaultsDbContext> options) : DbContext(options)
{
    public const string Schema = "vaults";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
    }
}
