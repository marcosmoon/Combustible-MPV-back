using Combustible.Api.Modules.FuelLoads.CaptureLoad;

namespace Combustible.Api.Modules.FuelLoads;

public static class FuelLoadsModule
{
    public static IServiceCollection AddFuelLoadsModule(this IServiceCollection services) =>
        services.AddScoped<FuelLoadService>();
}