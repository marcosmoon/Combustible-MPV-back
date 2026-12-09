using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>Effective tank and performance of a vehicle, used by the fuel load controls.</summary>
public sealed record VehicleSpecs(
    Guid VehicleId,
    decimal TankLiters,
    VehicleValueSource TankSource,
    decimal CombinedKmPerLiter,
    VehicleValueSource PerformanceSource,
    bool Active);

public class VehicleSpecsService(AppDbContext db)
{
    public async Task<VehicleSpecs?> GetAsync(Guid vehicleId, CancellationToken cancellationToken) =>
        await db.Set<Vehicle>()
            .AsNoTracking()
            .Where(v => v.Id == vehicleId)
            .Select(v => new VehicleSpecs(
                v.Id,
                v.TankLiters,
                v.TankLitersAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
                v.CombinedKmPerLiter,
                v.CombinedKmPerLiterAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
                v.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
}