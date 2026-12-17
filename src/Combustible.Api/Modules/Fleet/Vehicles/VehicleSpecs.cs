using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>Effective tank, performance and km per day of a vehicle, used by the fuel load controls.</summary>
public sealed record VehicleSpecs(
    Guid VehicleId,
    Guid FuelTypeId,
    decimal TankLiters,
    VehicleValueSource TankSource,
    decimal CombinedKmPerLiter,
    VehicleValueSource PerformanceSource,
    decimal KmPerDay,
    VehicleKmPerDaySource KmPerDaySource,
    bool Active);

public class VehicleSpecsService(AppDbContext db, CompanySettingsService companySettings)
{
    public async Task<VehicleSpecs?> GetAsync(Guid vehicleId, CancellationToken cancellationToken)
    {
        var vehicle = await db.Set<Vehicle>()
            .AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => new
            {
                v.Id,
                v.CompanyId,
                v.FuelTypeId,
                v.TankLiters,
                v.TankLitersAdjusted,
                v.CombinedKmPerLiter,
                v.CombinedKmPerLiterAdjusted,
                v.KmPerDay,
                v.IsActive,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (vehicle is null)
        {
            return null;
        }

        var defaultKmPerDay = (await companySettings.GetAsync(vehicle.CompanyId, cancellationToken)).DefaultKmPerDay;
        return new VehicleSpecs(
            vehicle.Id,
            vehicle.FuelTypeId,
            vehicle.TankLiters,
            vehicle.TankLitersAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
            vehicle.CombinedKmPerLiter,
            vehicle.CombinedKmPerLiterAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
            vehicle.KmPerDay ?? defaultKmPerDay,
            vehicle.KmPerDay is null ? VehicleKmPerDaySource.CompanyDefault : VehicleKmPerDaySource.Vehicle,
            vehicle.IsActive);
    }
}