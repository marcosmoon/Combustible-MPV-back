using Combustible.Api.Modules.StationsAndPrices.PriceImport;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;

namespace Combustible.Api.Modules.StationsAndPrices;

public static class StationsAndPricesModule
{
    public static IServiceCollection AddStationsAndPricesModule(this IServiceCollection services) =>
        services
            .AddScoped<CnePriceImporter>()
            .AddScoped<ReferencePriceCalculator>();
}