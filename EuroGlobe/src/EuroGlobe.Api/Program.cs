using System.Text.Json.Serialization;
using EuroGlobe.Accounts;
using EuroGlobe.Api.Controllers.Accounts;
using EuroGlobe.Api.Controllers.Demo;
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

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
