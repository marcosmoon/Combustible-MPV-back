using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Health;
using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess;
using Combustible.Api.Modules.Dashboard;
using Combustible.Api.Modules.Fleet;
using Combustible.Api.Modules.Fleet.RouteProvider;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.SourceMonitoring;
using Combustible.Api.Modules.StationsAndPrices;
using Combustible.Api.Modules.VehicleReference;

using Microsoft.EntityFrameworkCore;

using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers(o => o.Filters.Add<CompanyScopeFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddKeycloakAuthentication(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database")
    .AddCheck<SourcesHealthCheck>("external-sources");
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddAuditLogModule();
builder.Services.AddClientsAndAccessModule();
builder.Services.AddVehicleReferenceModule();
builder.Services.AddFleetModule();
builder.Services.AddRouteProviderRateLimit();
builder.Services.AddStationsAndPricesModule();
builder.Services.AddFuelLoadsModule();
builder.Services.AddAlertsModule();
builder.Services.AddDashboardModule();
builder.Services.AddSourceMonitoringModule();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

public partial class Program;