using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.ExpectedConsumption;

/// <summary>
/// Evaluates control 3 per vehicle-day group: every load of the same vehicle on the same day gets the same result,
/// computed from the day's total liters against the previous day with a load of that vehicle. It writes the
/// <c>LoadChecks</c> rows (creating or updating them) but never saves; the caller saves in its own transaction.
/// Loads must already be persisted so they can be found. Controls 1 and 2 are never re-evaluated. Unauthorized loads
/// neither form a group nor count as the previous load day.
/// </summary>
public class ExpectedConsumptionEvaluator(
    AppDbContext db,
    VehicleSpecsService vehicleSpecs,
    CompanySettingsService companySettings)
{
    /// <summary>Re-evaluates the group of <paramref name="date"/> and the next group of the vehicle, whose previous load day may have changed.</summary>
    public async Task ReevaluateAroundAsync(Guid vehicleId, DateOnly date, CancellationToken cancellationToken)
    {
        await ReevaluateDayAsync(vehicleId, date, cancellationToken);

        var nextDate = await db.Set<FuelLoad>()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized && l.LoadDate > date)
            .Select(l => (DateOnly?)l.LoadDate)
            .MinAsync(cancellationToken);
        if (nextDate is { } next)
        {
            await ReevaluateDayAsync(vehicleId, next, cancellationToken);
        }
    }

    /// <summary>Re-evaluates only the group of one vehicle on one day; does nothing when the vehicle has no load that day.</summary>
    public async Task ReevaluateDayAsync(Guid vehicleId, DateOnly date, CancellationToken cancellationToken)
    {
        var loads = await db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized && l.LoadDate == date)
            .Select(l => new { l.Id, l.CompanyId, l.DriverId, l.Liters, l.CreatedAt, l.RouteKm, l.Snapshot, l.VehicleCorrectedAt })
            .ToListAsync(cancellationToken);
        if (loads.Count == 0)
        {
            return;
        }

        var previousDate = await db.Set<FuelLoad>()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized && l.LoadDate < date)
            .Select(l => (DateOnly?)l.LoadDate)
            .MaxAsync(cancellationToken);
        var companyId = loads[0].CompanyId;
        // The day keeps the values of its first captured load: neither a later load of the same day nor one moved here
        // from another vehicle changes them.
        var snapshot = loads.OrderBy(l => l.VehicleCorrectedAt != null).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id).First().Snapshot;
        var specs = snapshot is null ? await vehicleSpecs.GetAsync(vehicleId, cancellationToken) : snapshot.Vehicle;
        var settings = snapshot?.Settings ?? await companySettings.GetAsync(companyId, cancellationToken);

        var input = new ControlInput(
            loads[0].DriverId,
            vehicleId,
            LoadDate: date,
            PreviousLoadDate: previousDate,
            GroupLiters: loads.Sum(l => l.Liters),
            // Every load of the day belongs to the same route of the day, so its km are not added up.
            RouteKm: loads.Max(l => l.RouteKm),
            KmPerDay: specs?.KmPerDay,
            KmPerDayOrigin: specs is null ? null : OriginOf(specs.KmPerDaySource),
            KmPerLiter: specs?.CombinedKmPerLiter,
            KmPerLiterOrigin: specs is null ? null : OriginOf(specs.PerformanceSource),
            PerformanceTolerancePercent: settings.PerformanceTolerancePercent);
        var outcome = FuelControls.CheckExpectedConsumption(input);

        var loadIds = loads.Select(l => l.Id).ToList();
        var existing = await db.Set<LoadCheck>()
            .Where(c => loadIds.Contains(c.FuelLoadId) && c.Control == LoadControl.ExpectedConsumption)
            .ToDictionaryAsync(c => c.FuelLoadId, cancellationToken);
        foreach (var load in loads)
        {
            if (!existing.TryGetValue(load.Id, out var check))
            {
                db.Add(new LoadCheck
                {
                    Id = Guid.NewGuid(),
                    CompanyId = load.CompanyId,
                    FuelLoadId = load.Id,
                    Control = LoadControl.ExpectedConsumption,
                    Result = outcome.Result,
                    Severity = outcome.Severity,
                    Reason = outcome.Reason,
                    Formula = outcome.Formula,
                    Values = outcome.Values,
                    CreatedAt = load.CreatedAt,
                });
                continue;
            }

            check.Apply(outcome);
        }
    }

    private static LoadCheckValueOrigin OriginOf(VehicleKmPerDaySource source) => source switch
    {
        VehicleKmPerDaySource.Vehicle => LoadCheckValueOrigin.Vehicle,
        VehicleKmPerDaySource.CompanyDefault => LoadCheckValueOrigin.CompanyDefault,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static LoadCheckValueOrigin OriginOf(VehicleValueSource source) => source switch
    {
        VehicleValueSource.Catalog => LoadCheckValueOrigin.Catalog,
        VehicleValueSource.Adjusted => LoadCheckValueOrigin.Adjusted,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };
}