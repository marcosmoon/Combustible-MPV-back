using Combustible.Api.Modules.StationsAndPrices.Lookup;
using Combustible.Api.Modules.StationsAndPrices.PriceImport;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations.RegisterStation;

namespace Combustible.Api.Modules.StationsAndPrices;

public static class StationsAndPricesModule
{
    public static IServiceCollection AddStationsAndPricesModule(this IServiceCollection services) =>
        services
            .AddScoped<CnePriceImporter>()
            .AddScoped<ReferencePriceCalculator>()
            .AddScoped<PriceLookup>()
            .AddScoped<RouteStationLookup>()
            .AddScoped<ManualStationService>();
}