using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Api.Database;

/// <summary>
/// <c>dotnet run --project src/EuroGlobe.Api -- --migrate</c>: applies every module's migrations to the database in
/// <c>ConnectionStrings:EuroGlobe</c> and exits (ADR-E001). Used for the shared Supabase database and a fresh local one.
/// Safe to repeat: a context with nothing pending is left as it is.
/// </summary>
public static class DatabaseMigrator
{
    public const string Argument = "--migrate";
    public const string ConnectionStringName = "EuroGlobe";

    public const string MissingConnectionString =
        "Set ConnectionStrings:EuroGlobe first (User Secrets or an environment variable, see docs/database).";

    public static bool IsRequested(IEnumerable<string> args) => args.Contains(Argument, StringComparer.OrdinalIgnoreCase);

    /// <summary>The shared Supabase database, which only gets migrations from <c>main</c> through <c>--migrate</c> (ADR-E001).</summary>
    public static bool IsSharedDatabase(string connectionString) =>
        connectionString.Contains(".supabase.com", StringComparison.OrdinalIgnoreCase);

    /// <returns>Each module's DbContext name with the migrations that were applied now (empty when up to date).</returns>
    public static async Task<IReadOnlyList<(string Context, IReadOnlyList<string> Applied)>> MigrateAllAsync(
        IServiceProvider services, ILogger logger, CancellationToken cancellationToken = default)
    {
        var results = new List<(string, IReadOnlyList<string>)>();
        await using var scope = services.CreateAsyncScope();

        foreach (var type in ContextTypes())
        {
            var db = (DbContext)scope.ServiceProvider.GetRequiredService(type);
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            await db.Database.MigrateAsync(cancellationToken);

            logger.LogInformation("{Context}: {Count} migration(s) applied{List}", type.Name, pending.Count,
                pending.Count == 0 ? " (up to date)" : ": " + string.Join(", ", pending));
            results.Add((type.Name, pending));
        }

        return results;
    }

    // Every module's DbContext, found in the EuroGlobe assemblies the API references, so a new module's database is
    // migrated without editing this list. Sorted, so runs are repeatable.
    internal static IReadOnlyList<Type> ContextTypes() =>
        typeof(DatabaseMigrator).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith("EuroGlobe.", StringComparison.Ordinal))
            .Select(Assembly.Load)
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false, IsClass: true } && t.IsSubclassOf(typeof(DbContext)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
}
