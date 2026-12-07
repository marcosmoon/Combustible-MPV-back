using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

namespace Combustible.Api.Modules.VehicleReference;

public static class VehicleReferenceModule
{
    public static IServiceCollection AddVehicleReferenceModule(this IServiceCollection services)
    {
        services.AddScoped<ConueeCatalogImporter>();
        services.AddScoped<VehicleModelService>();
        return services;
    }
}