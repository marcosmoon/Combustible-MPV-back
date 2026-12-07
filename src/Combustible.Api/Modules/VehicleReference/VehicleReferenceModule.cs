using Combustible.Api.Modules.VehicleReference.CatalogImport;

namespace Combustible.Api.Modules.VehicleReference;

public static class VehicleReferenceModule
{
    public static IServiceCollection AddVehicleReferenceModule(this IServiceCollection services)
    {
        services.AddScoped<ConueeCatalogImporter>();
        return services;
    }
}