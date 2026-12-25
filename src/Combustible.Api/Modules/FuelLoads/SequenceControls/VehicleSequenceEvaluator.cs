using System.Linq.Expressions;

using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.SequenceControls;

/// <summary>
/// Evaluates the controls that depend on the neighbours of a load in its vehicle sequence (odometer, real yield,
/// splitting) plus the schedule. A load changes the result of others, so <see cref="ReevaluateAroundAsync"/> rewrites
/// the rows of the load itself, of the next load of the vehicle (its previous load changed) and of the loads inside
/// the splitting window. Order of the loads of a vehicle: date, time, creation instant, id. It writes the
/// <c>LoadChecks</c> rows (creating or updating them) but never saves; the caller saves in its own transaction.
/// To correct a load's vehicle, call it once for the old vehicle and once for the new one. Unauthorized loads are not
/// part of the sequence: they are never evaluated here nor used as neighbours.
/// </summary>
public class VehicleSequenceEvaluator(
    AppDbContext db,
    VehicleSpecsService vehicleSpecs,
    CompanySettingsService companySettings)
{
    private static readonly LoadControl[] Controls =
        [LoadControl.OdometerConsistency, LoadControl.ActualYield, LoadControl.Splitting, LoadControl.Schedule];

    /// <summary>
    /// Re-evaluates the load at <paramref name="position"/> (when it still belongs to the vehicle), the first load after it
    /// and every load of the vehicle within the splitting window of its moment. Loads must already be persisted.
    /// </summary>
    public async Task ReevaluateAroundAsync(Guid vehicleId, LoadPosition position, CancellationToken cancellationToken)
    {
        var companyId = await db.Set<FuelLoad>()
            .Where(l => l.VehicleId == vehicleId)
            .Select(l => (Guid?)l.CompanyId)
            .FirstOrDefaultAsync(cancellationToken);
        if (companyId is not { } company)
        {
            return;
        }

        var settings = await companySettings.GetAsync(company, cancellationToken);
        var specs = await vehicleSpecs.GetAsync(vehicleId, cancellationToken);
        // Each load is judged with its own window, so the candidates cover the widest one a client can set.
        var windowDays = (int)Math.Ceiling(ClientSettingsDefaults.MaxSplittingWindowHours / 24m) + 1;

        var affected = (await LoadsBetweenAsync(vehicleId, position.Date.AddDays(-windowDays), position.Date.AddDays(windowDays), cancellationToken))
            .Where(l => l.Id == position.Id
                || FuelControls.MinutesBetween(l.LoadDate, l.LoadTime, position.Date, position.Time)
                    <= (l.Snapshot?.Settings ?? settings).SplittingWindowHours * 60m)
            .ToDictionary(l => l.Id);
        var next = await NextLoadAsync(vehicleId, position, cancellationToken);
        if (next is not null)
        {
            affected[next.Id] = next;
        }

        foreach (var load in affected.Values)
        {
            await EvaluateAsync(load, specs, settings, cancellationToken);
        }
    }

    private async Task EvaluateAsync(LoadMoment load, VehicleSpecs? currentSpecs, CompanySettings currentSettings, CancellationToken cancellationToken)
    {
        var settings = load.Snapshot?.Settings ?? currentSettings;
        var specs = load.Snapshot is null ? currentSpecs : load.Snapshot.Vehicle;
        var previousOdometer = await PreviousOdometerAsync(load, cancellationToken);
        var windowDays = (int)Math.Ceiling(settings.SplittingWindowHours / 24m) + 1;
        var closest = (await LoadsBetweenAsync(load.VehicleId, load.LoadDate.AddDays(-windowDays), load.LoadDate.AddDays(windowDays), cancellationToken))
            .Where(l => l.Id != load.Id)
            .OrderBy(l => FuelControls.MinutesBetween(l.LoadDate, l.LoadTime, load.LoadDate, load.LoadTime))
            .FirstOrDefault();

        var input = new ControlInput(
            load.DriverId,
            load.VehicleId,
            load.Liters,
            KmPerLiter: specs?.CombinedKmPerLiter,
            KmPerLiterOrigin: specs is null ? null : OriginOf(specs.PerformanceSource),
            PerformanceTolerancePercent: settings.PerformanceTolerancePercent,
            LoadDate: load.LoadDate,
            LoadTime: load.LoadTime,
            Odometer: load.Odometer,
            PreviousOdometer: previousOdometer,
            SplittingWindowHours: settings.SplittingWindowHours,
            OtherLoadDate: closest?.LoadDate,
            OtherLoadTime: closest?.LoadTime,
            RestrictedHoursStart: settings.RestrictedHoursStart,
            RestrictedHoursEnd: settings.RestrictedHoursEnd);

        var existing = await db.Set<LoadCheck>()
            .Where(c => c.FuelLoadId == load.Id && Controls.Contains(c.Control))
            .ToDictionaryAsync(c => c.Control, cancellationToken);
        foreach (var control in Controls)
        {
            var outcome = FuelControls.Check(control, input);
            if (!existing.TryGetValue(control, out var check))
            {
                db.Add(new LoadCheck
                {
                    Id = Guid.NewGuid(),
                    CompanyId = load.CompanyId,
                    FuelLoadId = load.Id,
                    Control = control,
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

    private Task<List<LoadMoment>> LoadsBetweenAsync(Guid vehicleId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized && l.LoadDate >= from && l.LoadDate <= to)
            .Select(l => new LoadMoment(l.Id, l.CompanyId, vehicleId, l.DriverId, l.Liters, l.LoadDate, l.LoadTime, l.CreatedAt, l.Odometer, l.Snapshot))
            .ToListAsync(cancellationToken);

    private Task<LoadMoment?> NextLoadAsync(Guid vehicleId, LoadPosition p, CancellationToken cancellationToken) =>
        db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized)
            .Where(IsAfter(p))
            .OrderBy(l => l.LoadDate).ThenBy(l => l.LoadTime).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .Select(l => new LoadMoment(l.Id, l.CompanyId, vehicleId, l.DriverId, l.Liters, l.LoadDate, l.LoadTime, l.CreatedAt, l.Odometer, l.Snapshot))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Odometer of the latest earlier authorized load of the same vehicle that has one; <c>null</c> when there is none.</summary>
    private Task<int?> PreviousOdometerAsync(LoadMoment load, CancellationToken cancellationToken) =>
        db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.VehicleId == load.VehicleId && l.Authorization == LoadAuthorization.Authorized && l.Odometer != null)
            .Where(IsBefore(new LoadPosition(load.LoadDate, load.LoadTime, load.CreatedAt, load.Id)))
            .OrderByDescending(l => l.LoadDate).ThenByDescending(l => l.LoadTime).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id)
            .Select(l => l.Odometer)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Date of the latest authorized load of the vehicle before <paramref name="position"/> (same order as the sequence:
    /// date, time, creation instant, id); <c>null</c> when it has none. Used by the amount cap at capture time.
    /// </summary>
    public Task<DateOnly?> PreviousLoadDateAsync(Guid vehicleId, LoadPosition position, CancellationToken cancellationToken) =>
        db.Set<FuelLoad>()
            .AsNoTracking()
            .Where(l => l.VehicleId == vehicleId && l.Authorization == LoadAuthorization.Authorized)
            .Where(IsBefore(position))
            .OrderByDescending(l => l.LoadDate).ThenByDescending(l => l.LoadTime).ThenByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id)
            .Select(l => (DateOnly?)l.LoadDate)
            .FirstOrDefaultAsync(cancellationToken);

    private static Expression<Func<FuelLoad, bool>> IsBefore(LoadPosition p) =>
        l => l.LoadDate < p.Date
            || (l.LoadDate == p.Date && (l.LoadTime < p.Time
                || (l.LoadTime == p.Time && (l.CreatedAt < p.CreatedAt
                    || (l.CreatedAt == p.CreatedAt && l.Id.CompareTo(p.Id) < 0)))));

    private static Expression<Func<FuelLoad, bool>> IsAfter(LoadPosition p) =>
        l => l.LoadDate > p.Date
            || (l.LoadDate == p.Date && (l.LoadTime > p.Time
                || (l.LoadTime == p.Time && (l.CreatedAt > p.CreatedAt
                    || (l.CreatedAt == p.CreatedAt && l.Id.CompareTo(p.Id) > 0)))));

    private static LoadCheckValueOrigin OriginOf(VehicleValueSource source) => source switch
    {
        VehicleValueSource.Catalog => LoadCheckValueOrigin.Catalog,
        VehicleValueSource.Adjusted => LoadCheckValueOrigin.Adjusted,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private sealed record LoadMoment(
        Guid Id,
        Guid CompanyId,
        Guid VehicleId,
        Guid? DriverId,
        decimal Liters,
        DateOnly LoadDate,
        TimeOnly LoadTime,
        DateTimeOffset CreatedAt,
        int? Odometer,
        LoadSnapshot? Snapshot);
}