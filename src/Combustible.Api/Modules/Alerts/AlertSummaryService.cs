using Combustible.Api.Data;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Alerts;

/// <summary>Counts of the alerts of the company; read by the dashboard and the vehicle performance screen.</summary>
public class AlertSummaryService(AppDbContext db)
{
    /// <summary>Alerts of authorized loads whose load date is in <paramref name="fromDate"/>..<paramref name="toDate"/>, grouped by vehicle, day, severity and review status.</summary>
    public Task<List<AlertGroup>> GroupsAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken) =>
        (from c in db.Set<LoadCheck>().AsNoTracking()
         join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
         where c.Result == LoadCheckResult.Alert
            && l.Authorization == LoadAuthorization.Authorized
            && l.LoadDate >= fromDate
            && l.LoadDate <= toDate
         group c by new { l.VehicleId, l.LoadDate, c.Severity, c.ReviewStatus } into g
         select new AlertGroup(g.Key.VehicleId, g.Key.LoadDate, g.Key.Severity!.Value, g.Key.ReviewStatus, g.Count()))
        .ToListAsync(cancellationToken);

    /// <summary>The same alerts as <see cref="GroupsAsync"/> grouped by the driver of the load.</summary>
    public Task<List<DriverAlertGroup>> DriverGroupsAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken) =>
        (from c in db.Set<LoadCheck>().AsNoTracking()
         join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
         where c.Result == LoadCheckResult.Alert
            && l.Authorization == LoadAuthorization.Authorized
            && l.LoadDate >= fromDate
            && l.LoadDate <= toDate
         group c by new { l.DriverId, c.Severity, c.ReviewStatus } into g
         select new DriverAlertGroup(g.Key.DriverId, g.Key.Severity!.Value, g.Key.ReviewStatus, g.Count()))
        .ToListAsync(cancellationToken);

    /// <summary>Rule D4 over the alerts of the range that are open or were closed as a confirmed deviation.</summary>
    public async Task<EstimatedLoss> LossAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken) =>
        EstimatedLossCalculator.Compute(await LossRowsAsync(fromDate, toDate, cancellationToken));

    /// <summary>The loss of <see cref="LossAsync"/> load by load.</summary>
    public async Task<IReadOnlyList<LoadLoss>> LossByLoadAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken) =>
        EstimatedLossCalculator.ByLoad(await LossRowsAsync(fromDate, toDate, cancellationToken));

    private async Task<List<LossRow>> LossRowsAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var rows = await (from c in db.Set<LoadCheck>().AsNoTracking()
                          join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
                          where c.Result == LoadCheckResult.Alert
                             && l.Authorization == LoadAuthorization.Authorized
                             && l.LoadDate >= fromDate
                             && l.LoadDate <= toDate
                             && (c.Control == LoadControl.TankCapacity || c.Control == LoadControl.FuelPrice || c.Control == LoadControl.ExpectedConsumption)
                             && (c.ReviewStatus == AlertReviewStatus.Open || c.ReviewReason == AlertReviewReason.ConfirmedDeviation)
                          select new LossRow(c.Control, c.Values, l.Id, l.VehicleId, l.LoadDate, l.LoadTime, l.Liters, l.PricePerLiter))
            .ToListAsync(cancellationToken);
        return rows;
    }

    /// <summary>How many closed alerts were a real deviation, out of all the closed ones: the hits of the hypothesis.</summary>
    public async Task<(int Reviewed, int Confirmed)> ReviewOutcomeAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var counts = await (from c in db.Set<LoadCheck>().AsNoTracking()
                            join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
                            where c.Result == LoadCheckResult.Alert
                               && c.ReviewStatus == AlertReviewStatus.Reviewed
                               && l.Authorization == LoadAuthorization.Authorized
                               && l.LoadDate >= fromDate
                               && l.LoadDate <= toDate
                            group c by c.ReviewReason into g
                            select new { Reason = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return (counts.Sum(c => c.Count), counts.Where(c => c.Reason == AlertReviewReason.ConfirmedDeviation).Sum(c => c.Count));
    }
}