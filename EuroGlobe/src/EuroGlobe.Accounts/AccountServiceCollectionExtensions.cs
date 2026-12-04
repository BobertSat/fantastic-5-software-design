using EuroGlobe.Accounts.Persistence;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Accounts.Services;
using EuroGlobe.Accounts.Transfers;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Accounts;

public static class AccountServiceCollectionExtensions
{
    // With ConnectionStrings:EuroGlobe accounts live in PostgreSQL; without it (no Docker) they stay in memory.
    public static IServiceCollection AddAccountsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("EuroGlobe");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton<IAccountRepository, InMemoryAccountRepository>();
            services.AddSingleton<ITransactionRepository, InMemoryTransactionRepository>();
        }
        else
        {
            services.AddDbContext<AccountsDbContext>(db => db
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AccountsDbContext.Schema))
                .UseSnakeCaseNamingConvention());
            services.AddScoped<IAccountRepository, EfAccountRepository>();
            services.AddScoped<ITransactionRepository, EfTransactionRepository>();
        }

        services.AddScoped<IAuditLog, ConsoleAuditLog>();
        services.AddScoped<IScaService, MockScaService>();
        services.AddScoped<ISepaGateway, MockSepaGateway>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<AccountManagementService>();
        services.AddHostedService<PrimaryAccountOpener>();

        return services;
    }

    // Applies the accounts migrations: for other modules' tests that start the real Accounts module on a new database.
    public static async Task MigrateAccountsDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.MigrateAsync(cancellationToken);
    }
}