using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.FuelLoads.ExpectedConsumption;
using Combustible.Api.Modules.FuelLoads.ListLoads;

namespace Combustible.Api.Modules.FuelLoads;

public static class FuelLoadsModule
{
    public static IServiceCollection AddFuelLoadsModule(this IServiceCollection services) =>
        services
            .AddScoped<ExpectedConsumptionEvaluator>()
            .AddScoped<FuelLoadService>()
            .AddScoped<FuelLoadListService>();
}