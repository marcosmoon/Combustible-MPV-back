using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.Modules.Fleet;

public static class FleetModule
{
    public static IServiceCollection AddFleetModule(this IServiceCollection services)
    {
        services.AddScoped<VehicleService>();
        services.AddScoped<VehicleSpecsService>();
        services.AddScoped<DriverService>();
        services.AddScoped<DriverLookup>();
        services.AddScoped<LocationService>();
        services.AddScoped<RouteService>();
        return services;
    }
}