using Combustible.Api.Modules.Fleet.Assignments;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.RouteProvider;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.Modules.Fleet;

public static class FleetModule
{
    public static IServiceCollection AddFleetModule(this IServiceCollection services)
    {
        services.AddScoped<VehicleService>();
        services.AddScoped<VehicleImportService>();
        services.AddScoped<VehicleSpecsService>();
        services.AddScoped<DriverService>();
        services.AddScoped<DriverAppAccessService>();
        services.AddScoped<DriverLookup>();
        services.AddScoped<LocationService>();
        services.AddScoped<RouteService>();
        services.AddScoped<RouteEstimator>();
        services.AddScoped<AssignmentService>();
        services.AddScoped<AssignmentImportService>();
        services.AddScoped<AssignmentWeekService>();
        services.AddHttpClient<IRouteProvider, GoogleRouteProvider>(client => client.Timeout = TimeSpan.FromSeconds(15));
        return services;
    }
}