using System.Text.Json.Serialization;
using EuroGlobe.Accounts;
using EuroGlobe.Api.Controllers.Accounts;
using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Api.Database;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Dashboard;
using EuroGlobe.Identity;
using EuroGlobe.Investments;
using EuroGlobe.Jobs;
using EuroGlobe.Leasing;
using EuroGlobe.Messaging;
using EuroGlobe.Mortgages;
using EuroGlobe.Payments.Services;
using EuroGlobe.Vaults;

var builder = WebApplication.CreateBuilder(args);


builder.Services.AddControllers(options => options.Filters.Add<AccountProblemDetailsFilter>())
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
// Browser frontends (ADR-E002): any origin in Development; elsewhere only Cors:AllowedOrigins, none until it is set.
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (builder.Environment.IsDevelopment())
    {
        policy.AllowAnyOrigin();
    }
    else
    {
        policy.WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []);
    }

    policy.AllowAnyHeader().AllowAnyMethod();
}));
builder.Services.AddSingleton<IEventBus, InMemoryEventBus>();
builder.Services.AddAccountsModule(builder.Configuration);
builder.Services.AddScoped<ICardPaymentService, CardPaymentService>();
builder.Services.AddEuroGlobeJobs(builder.Configuration, builder.Environment);
builder.Services.AddDemoAdminEndpoints(builder.Configuration, builder.Environment);
builder.Services.AddMortgagesModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddVaultsModule(builder.Configuration);
builder.Services.AddLeasingModule(builder.Configuration);
builder.Services.AddInvestmentsModule(builder.Configuration);
builder.Services.AddDashboardModule();

if (DatabaseMigrator.IsRequested(args))
{
    // Only "Applying migration ..." lines: EF's SQL log (and its expected error while checking a brand-new
    // database for the history table) would make a successful run look broken.
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
}

var app = builder.Build();

// One-off: apply every module's migrations and exit, e.g. against the shared Supabase database (ADR-E001).
if (DatabaseMigrator.IsRequested(args))
{
    if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString(DatabaseMigrator.ConnectionStringName)))
    {
        app.Logger.LogError("Set ConnectionStrings:EuroGlobe first (User Secrets or an environment variable, see docs/database).");
        Environment.ExitCode = 1;
        return;
    }

    await DatabaseMigrator.MigrateAllAsync(app.Services, app.Logger);
    return;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
