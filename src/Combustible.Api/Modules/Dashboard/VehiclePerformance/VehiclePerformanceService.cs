using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Dashboard.VehiclePerformance;

public class VehiclePerformanceService(
    AppDbContext db,
    AlertSummaryService alertSummary,
    CompanySettingsService companySettings,
    TimeProvider timeProvider)
{
    public const int MaxDays = 365;

    public async Task<Outcome<VehiclePerformanceResponse>> GetAsync(int days, Guid companyId, CancellationToken cancellationToken)
    {
        if (days is < 1 or > MaxDays)
        {
            return Outcome<VehiclePerformanceResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["days"] = [$"Los días deben estar entre 1 y {MaxDays}."],
            });
        }

        var to = MexicoTime.Today(timeProvider);
        var from = to.AddDays(1 - days);

        var vehicles = await db.Set<Vehicle>().AsNoTracking()
            .Select(v => new { v.Id, v.Plate, v.IsActive, v.CombinedKmPerLiter, v.CombinedKmPerLiterAdjusted })
            .ToListAsync(cancellationToken);
        var loads = (await db.Set<FuelLoad>().AsNoTracking()
                .Where(l => l.Authorization == LoadAuthorization.Authorized && l.VehicleId != null && l.LoadDate >= from && l.LoadDate <= to)
                .OrderBy(l => l.LoadDate).ThenBy(l => l.LoadTime).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id)
                .Select(l => new { VehicleId = l.VehicleId!.Value, l.Odometer, l.Liters })
                .ToListAsync(cancellationToken))
            .ToLookup(l => l.VehicleId);
        var alerts = await alertSummary.GroupsAsync(from, to, cancellationToken);
        var tolerance = (await companySettings.GetAsync(companyId, cancellationToken)).PerformanceTolerancePercent;

        var items = vehicles
            .Select(v =>
            {
                var vehicleLoads = loads[v.Id].ToList();
                var readings = vehicleLoads
                    .Where(l => l.Odometer is not null)
                    .Select(l => new OdometerReading(l.Odometer!.Value, l.Liters))
                    .ToList();
                var yield = YieldCalculator.Compute(readings);
                var actual = yield.KmPerLiter;
                return new VehiclePerformanceItem(
                    v.Id,
                    v.Plate,
                    v.IsActive,
                    v.CombinedKmPerLiter,
                    v.CombinedKmPerLiterAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
                    actual,
                    yield.KmTravelled,
                    yield.LitersUsed,
                    vehicleLoads.Count,
                    YieldCalculator.DeviationPercent(actual, v.CombinedKmPerLiter),
                    AlertScoring.CountsOf(alerts, v.Id).Score);
            })
            .OrderBy(i => i.DeviationPercent is null ? 1 : 0)
            .ThenBy(i => i.DeviationPercent)
            .ThenBy(i => i.Plate, StringComparer.Ordinal)
            .ToList();

        return Outcome<VehiclePerformanceResponse>.Ok(new VehiclePerformanceResponse(from, to, tolerance, items));
    }
}