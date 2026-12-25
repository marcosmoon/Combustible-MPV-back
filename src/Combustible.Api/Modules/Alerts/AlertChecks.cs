using Combustible.Api.Data;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Alerts;

/// <summary>Which checks are alerts of their own.</summary>
public static class AlertChecks
{
    /// <summary>
    /// Every alerted check of an authorized load, and one per unauthorized load: its most severe alerted check stands for
    /// the single "unauthorized load" alert.
    /// </summary>
    public static IQueryable<LoadCheck> Listed(AppDbContext db) =>
        from c in db.Set<LoadCheck>()
        join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
        where c.Result == LoadCheckResult.Alert
            && (l.Authorization == LoadAuthorization.Authorized
                || !db.Set<LoadCheck>().Any(o => o.FuelLoadId == c.FuelLoadId
                    && o.Result == LoadCheckResult.Alert
                    && ((o.Severity == LoadCheckSeverity.Critical ? 0 : o.Severity == LoadCheckSeverity.Medium ? 1 : 2)
                            < (c.Severity == LoadCheckSeverity.Critical ? 0 : c.Severity == LoadCheckSeverity.Medium ? 1 : 2)
                        || (o.Severity == c.Severity && o.Id.CompareTo(c.Id) < 0))))
        select c;
}