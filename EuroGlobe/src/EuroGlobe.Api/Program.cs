using System.Text.Json.Serialization;
using EuroGlobe.Accounts;
using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity;
using EuroGlobe.Jobs;
using EuroGlobe.Messaging;
using EuroGlobe.Mortgages;

var builder = WebApplication.CreateBuilder(args);


builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddSingleton<IEventBus, InMemoryEventBus>();
builder.Services.AddAccountsModule();
builder.Services.AddEuroGlobeJobs(builder.Configuration, builder.Environment);
builder.Services.AddDemoAdminEndpoints(builder.Configuration, builder.Environment);
builder.Services.AddMortgagesModule(builder.Configuration);
builder.Services.AddIdentityModule(builder.Configuration);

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
