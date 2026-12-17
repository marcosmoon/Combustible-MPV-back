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
}