using Combustible.Api.Modules.StationsAndPrices.PriceImport;

namespace Combustible.Api.Modules.StationsAndPrices;

public static class StationsAndPricesModule
{
    public static IServiceCollection AddStationsAndPricesModule(this IServiceCollection services) =>
        services.AddScoped<CnePriceImporter>();
}