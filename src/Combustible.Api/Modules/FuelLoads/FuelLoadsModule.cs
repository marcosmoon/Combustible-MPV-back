using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.FuelLoads.ExpectedConsumption;
using Combustible.Api.Modules.FuelLoads.ImportLoads;
using Combustible.Api.Modules.FuelLoads.ListLoads;
using Combustible.Api.Modules.FuelLoads.SequenceControls;
using Combustible.Api.Modules.FuelLoads.TicketControls;

namespace Combustible.Api.Modules.FuelLoads;

public static class FuelLoadsModule
{
    public static IServiceCollection AddFuelLoadsModule(this IServiceCollection services) =>
        services
            .AddScoped<ExpectedConsumptionEvaluator>()
            .AddScoped<VehicleSequenceEvaluator>()
            .AddScoped<TicketControlsEvaluator>()
            .AddScoped<AttachTicketService>()
            .AddSingleton<TicketDeadlineSweeper>()
            .AddHostedService<TicketDeadlineWorker>()
            .AddScoped<FuelLoadService>()
            .AddScoped<FuelLoadImportService>()
            .AddScoped<FuelLoadListService>()
            .AddScoped<DriverHome.DriverHomeService>();
}