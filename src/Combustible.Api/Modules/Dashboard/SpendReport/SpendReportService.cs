using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Dashboard.SpendReport;

public class SpendReportService(AppDbContext db, AlertSummaryService alertSummary, TimeProvider timeProvider)
{
    public const int MaxDays = 365;
    public const string ByVehicle = "vehicle";
    public const string ByDriver = "driver";
    public const string Unassigned = "Sin asignar";
    public const string DeletedRecord = "Registro eliminado";

    private sealed record Totals(Guid? Key, decimal Amount, decimal Liters, int Count);

    public async Task<Outcome<SpendReportResponse>> GetAsync(int days, string? groupBy, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (days is < 1 or > MaxDays)
        {
            errors["days"] = [$"Los días deben estar entre 1 y {MaxDays}."];
        }

        var grouping = (groupBy ?? ByVehicle).Trim().ToLowerInvariant();
        if (grouping is not (ByVehicle or ByDriver))
        {
            errors["groupBy"] = ["La agrupación debe ser vehicle o driver."];
        }

        if (errors.Count > 0)
        {
            return Outcome<SpendReportResponse>.Invalid(errors);
        }

        var to = MexicoTime.Today(timeProvider);
        var from = to.AddDays(1 - days);
        var loads = db.Set<FuelLoad>().AsNoTracking()
            .Where(l => l.Authorization == LoadAuthorization.Authorized && l.LoadDate >= from && l.LoadDate <= to);

        var items = grouping == ByVehicle
            ? await ByVehicleAsync(loads, from, to, cancellationToken)
            : await ByDriverAsync(loads, from, to, cancellationToken);

        var ordered = items
            .OrderByDescending(i => i.Score)
            .ThenByDescending(i => i.Amount)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToList();
        var totals = new SpendReportTotals(ordered.Sum(i => i.Amount), ordered.Sum(i => i.Liters), ordered.Sum(i => i.LoadsCount));
        return Outcome<SpendReportResponse>.Ok(new SpendReportResponse(from, to, grouping, totals, ordered));
    }

    private async Task<List<SpendReportItem>> ByVehicleAsync(IQueryable<FuelLoad> loads, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var totals = await loads
            .GroupBy(l => l.VehicleId)
            .Select(g => new Totals(g.Key, g.Sum(l => l.Amount), g.Sum(l => l.Liters), g.Count()))
            .ToListAsync(cancellationToken);
        var names = await db.Set<Vehicle>().AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Plate, cancellationToken);
        var alerts = await alertSummary.GroupsAsync(from, to, cancellationToken);
        return totals.Select(t => ToItem(t, names, AlertScoring.CountsOf(alerts, t.Key))).ToList();
    }

    private async Task<List<SpendReportItem>> ByDriverAsync(IQueryable<FuelLoad> loads, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var totals = await loads
            .GroupBy(l => l.DriverId)
            .Select(g => new Totals(g.Key, g.Sum(l => l.Amount), g.Sum(l => l.Liters), g.Count()))
            .ToListAsync(cancellationToken);
        var names = await db.Set<Driver>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        var alerts = await alertSummary.DriverGroupsAsync(from, to, cancellationToken);
        return totals.Select(t => ToItem(t, names, AlertScoring.CountsOfDriver(alerts, t.Key))).ToList();
    }

    private static string NameOf(Guid? key, Dictionary<Guid, string> names) =>
        key is not { } id ? Unassigned : names.GetValueOrDefault(id, DeletedRecord);

    private static SpendReportItem ToItem(Totals t, Dictionary<Guid, string> names, VehicleAlertCounts counts) =>
        new(
            t.Key,
            NameOf(t.Key, names),
            t.Amount,
            t.Liters,
            t.Count,
            t.Liters == 0 ? null : Math.Round(t.Amount / t.Liters, 3),
            counts.Score,
            counts.Critical,
            counts.Medium,
            counts.Low);
}