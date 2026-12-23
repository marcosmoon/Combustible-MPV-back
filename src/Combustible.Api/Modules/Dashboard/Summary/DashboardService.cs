using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Dashboard.Summary;

public class DashboardService(AppDbContext db, AlertSummaryService alertSummary, TimeProvider timeProvider)
{
    public const int MaxDays = 365;
    public const int TopVehicles = 10;

    public async Task<Outcome<DashboardResponse>> GetAsync(int days, CancellationToken cancellationToken)
    {
        if (days is < 1 or > MaxDays)
        {
            return Outcome<DashboardResponse>.Invalid(InvalidDays());
        }

        var (from, to) = Range(days);
        var loads = db.Set<FuelLoad>().AsNoTracking().Where(l => l.LoadDate >= from && l.LoadDate <= to);

        var unauthorizedCount = await loads.CountAsync(l => l.Authorization == LoadAuthorization.Unauthorized, cancellationToken);
        var authorized = loads.Where(l => l.Authorization == LoadAuthorization.Authorized);
        var pendingTicketCount = await authorized.CountAsync(l => l.TicketUuid == null, cancellationToken);
        var perDay = await authorized
            .GroupBy(l => l.LoadDate)
            .Select(g => new { Date = g.Key, Amount = g.Sum(l => l.Amount), Liters = g.Sum(l => l.Liters), Count = g.Count() })
            .ToListAsync(cancellationToken);
        var perVehicle = await authorized
            .Where(l => l.VehicleId != null)
            .GroupBy(l => l.VehicleId!.Value)
            .Select(g => new { VehicleId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var alerts = await alertSummary.GroupsAsync(from, to, cancellationToken);
        var loss = await alertSummary.LossAsync(from, to, cancellationToken);
        var (reviewed, confirmed) = await alertSummary.ReviewOutcomeAsync(from, to, cancellationToken);
        var open = alerts.Where(a => a.Status == AlertReviewStatus.Open).ToList();
        var criticalDays = open.Where(a => a.Severity == LoadCheckSeverity.Critical).Select(a => a.LoadDate).ToHashSet();

        var byDate = perDay.ToDictionary(d => d.Date);
        var daily = Enumerable.Range(0, days)
            .Select(offset => from.AddDays(offset))
            .Select(date => byDate.TryGetValue(date, out var day)
                ? new DailySpend(date, day.Amount, day.Liters, criticalDays.Contains(date))
                : new DailySpend(date, 0m, 0m, criticalDays.Contains(date)))
            .ToList();

        var totalAmount = perDay.Sum(d => d.Amount);
        var totalLiters = perDay.Sum(d => d.Liters);
        return Outcome<DashboardResponse>.Ok(new DashboardResponse(
            from,
            to,
            perDay.Sum(d => d.Count),
            totalAmount,
            totalLiters,
            totalLiters > 0 ? Math.Round(totalAmount / totalLiters, 3, MidpointRounding.AwayFromZero) : 0m,
            unauthorizedCount,
            open.Sum(a => a.Count),
            open.Where(a => a.Severity == LoadCheckSeverity.Critical).Sum(a => a.Count),
            pendingTicketCount,
            loss.ExcessLitersAmount,
            loss.OverpriceAmount,
            loss.Total,
            reviewed,
            confirmed,
            daily,
            await VehicleRiskAsync(alerts, perVehicle.ToDictionary(v => v.VehicleId, v => v.Count), cancellationToken)));
    }

    /// <summary>The loads behind the estimated loss of the same period, newest first.</summary>
    public async Task<Outcome<IReadOnlyList<LossDetail>>> LossDetailAsync(int days, CancellationToken cancellationToken)
    {
        if (days is < 1 or > MaxDays)
        {
            return Outcome<IReadOnlyList<LossDetail>>.Invalid(InvalidDays());
        }

        var (from, to) = Range(days);
        var losses = (await alertSummary.LossByLoadAsync(from, to, cancellationToken)).ToDictionary(l => l.LoadId);
        var loadIds = losses.Keys.ToList();
        // Left joins: a load can have no vehicle or driver, and both keep their loads after being deactivated.
        var loads = await (from l in db.Set<FuelLoad>().AsNoTracking()
                           where loadIds.Contains(l.Id)
                           join v in db.Set<Vehicle>() on l.VehicleId equals v.Id into vehicles
                           from v in vehicles.DefaultIfEmpty()
                           join d in db.Set<Driver>() on l.DriverId equals d.Id into drivers
                           from d in drivers.DefaultIfEmpty()
                           select new { l.Id, l.LoadDate, l.LoadTime, Plate = v == null ? null : v.Plate, Driver = d == null ? null : d.Name })
            .ToListAsync(cancellationToken);

        return Outcome<IReadOnlyList<LossDetail>>.Ok(loads
            .OrderByDescending(l => l.LoadDate)
            .ThenByDescending(l => l.LoadTime)
            .Select(l =>
            {
                var loss = losses[l.Id];
                return new LossDetail(l.LoadDate, l.LoadTime, l.Plate, l.Driver, loss.ExcessLiters, loss.ExcessLitersAmount, loss.OverpriceAmount, loss.Total);
            })
            .ToList());
    }

    private static Dictionary<string, string[]> InvalidDays() => new()
    {
        ["days"] = [$"Los días deben estar entre 1 y {MaxDays}."],
    };

    private (DateOnly From, DateOnly To) Range(int days)
    {
        var to = MexicoTime.Today(timeProvider);
        return (to.AddDays(1 - days), to);
    }

    private async Task<List<VehicleRisk>> VehicleRiskAsync(
        List<AlertGroup> alerts,
        Dictionary<Guid, int> loadsByVehicle,
        CancellationToken cancellationToken)
    {
        var vehicleIds = alerts.Where(a => a.VehicleId is not null).Select(a => a.VehicleId!.Value)
            .Concat(loadsByVehicle.Keys)
            .Distinct()
            .ToList();
        // Vehicles of any status: a deactivated vehicle keeps its loads and alerts.
        var plates = await db.Set<Vehicle>().AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Plate, cancellationToken);
        var ranked = vehicleIds
            .Where(plates.ContainsKey)
            .Select(id => new { Id = id, Plate = plates[id], Counts = AlertScoring.CountsOf(alerts, id), Loads = loadsByVehicle.GetValueOrDefault(id) })
            .OrderByDescending(v => v.Counts.Score)
            .ThenByDescending(v => v.Loads)
            .ThenBy(v => v.Plate, StringComparer.Ordinal)
            .Take(TopVehicles)
            .ToList();
        var topIds = ranked.Select(v => v.Id).ToList();

        var drivers = (await db.Set<Driver>().AsNoTracking()
                .Where(d => d.VehicleId != null && topIds.Contains(d.VehicleId.Value))
                .OrderBy(d => d.Name)
                .Select(d => new { VehicleId = d.VehicleId!.Value, d.Name })
                .ToListAsync(cancellationToken))
            .GroupBy(d => d.VehicleId)
            .ToDictionary(g => g.Key, g => g.First().Name);

        return ranked
            .Select(v => new VehicleRisk(
                v.Id,
                v.Plate,
                drivers.GetValueOrDefault(v.Id),
                v.Counts.Score,
                v.Counts.Critical,
                v.Counts.Medium,
                v.Counts.Low,
                v.Loads))
            .ToList();
    }
}