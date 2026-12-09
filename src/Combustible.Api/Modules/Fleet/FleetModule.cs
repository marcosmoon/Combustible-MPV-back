using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.Modules.Fleet;

public static class FleetModule
{
    public static IServiceCollection AddFleetModule(this IServiceCollection services)
    {
        services.AddScoped<VehicleService>();
        services.AddScoped<VehicleSpecsService>();
        return services;
    }
}