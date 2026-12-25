using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.TicketControls;

/// <summary>
/// Turns the pending ticket deadline check of every authorized load without a ticket into an alert once its deadline has
/// passed. One company at a time, each in its own scope bound to that company (the EF query filters stay on). Idempotent
/// and safe to run in several instances: it only touches checks that are not yet an alert and re-reads the load state in
/// the same batch it writes, so a ticket attached meanwhile is never overwritten (the attach commits last).
/// </summary>
public class TicketDeadlineSweeper(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<TicketDeadlineSweeper> logger)
{
    private const int BatchSize = 500;

    /// <summary>Sweeps every client; a failing company is logged and does not stop the others. Returns how many checks became an alert.</summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        List<Guid> companyIds;
        using (var scope = scopeFactory.CreateScope())
        {
            companyIds = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Clients
                .AsNoTracking()
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);
        }

        var alerted = 0;
        foreach (var companyId in companyIds)
        {
            try
            {
                alerted += await SweepCompanyAsync(companyId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not sweep the ticket deadlines of company {CompanyId}", companyId);
            }
        }

        return alerted;
    }

    private async Task<int> SweepCompanyAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var today = MexicoTime.Today(timeProvider);
        var alerted = 0;
        var notDue = 0;
        (int Read, int Alerted) batch;
        do
        {
            batch = await SweepBatchAsync(companyId, today, notDue, cancellationToken);
            alerted += batch.Alerted;
            notDue += batch.Read - batch.Alerted;
        }
        while (batch.Read == BatchSize && !cancellationToken.IsCancellationRequested);

        return alerted;
    }

    private async Task<(int Read, int Alerted)> SweepBatchAsync(Guid companyId, DateOnly today, int skip, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = await scope.ServiceProvider.GetRequiredService<CompanySettingsService>().GetAsync(companyId, cancellationToken);

        // Each load has the deadline it was captured with, so every pending one is read and the due ones are alerted.
        // Loads that are not authorized keep their "Carga no autorizada." check, so they are not part of the sweep.
        var pending = await (
            from check in db.Set<LoadCheck>()
            join load in db.Set<FuelLoad>() on check.FuelLoadId equals load.Id
            where check.Control == LoadControl.TicketDeadline
                && check.Result != LoadCheckResult.Alert
                && load.TicketUuid == null
                && load.Authorization == LoadAuthorization.Authorized
                && load.LoadDate < today
            orderby load.LoadDate, check.Id
            select new { Check = check, load.LoadDate, load.Snapshot })
            .Skip(skip)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var due = pending
            .Select(p => new { p.Check, p.LoadDate, Days = p.Snapshot?.Settings.TicketDeadlineDays ?? settings.TicketDeadlineDays })
            .Where(p => p.LoadDate < today.AddDays(-p.Days))
            .ToList();
        foreach (var item in due)
        {
            var input = new ControlInput(
                null,
                null,
                LoadDate: item.LoadDate,
                TicketDeadlineDays: item.Days,
                Today: today);
            var outcome = FuelControls.CheckTicketDeadline(input);
            item.Check.Apply(outcome);
        }

        await db.SaveChangesAsync(cancellationToken);
        return (pending.Count, due.Count);
    }
}