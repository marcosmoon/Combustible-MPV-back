using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.FuelLoads.ExpectedConsumption;
using Combustible.Api.Modules.FuelLoads.ListLoads;
using Combustible.Api.Modules.FuelLoads.SequenceControls;

namespace Combustible.Api.Modules.FuelLoads;

public static class FuelLoadsModule
{
    public static IServiceCollection AddFuelLoadsModule(this IServiceCollection services) =>
        services
            .AddScoped<ExpectedConsumptionEvaluator>()
            .AddScoped<VehicleSequenceEvaluator>()
            .AddScoped<FuelLoadService>()
            .AddScoped<FuelLoadListService>();
}