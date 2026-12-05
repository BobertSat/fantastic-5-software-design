using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Dashboard;

public static class DashboardModule
{
    // Needs IAccountService (Accounts), IInvestmentSummaryService (Investments) and IClock (Jobs). No database of its own.
    public static IServiceCollection AddDashboardModule(this IServiceCollection services)
    {
        services.TryAddScoped<IDashboardService, DashboardService>();
        return services;
    }
}
