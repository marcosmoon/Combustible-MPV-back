using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

/// <summary>Requests the runs that sources with a daily schedule are due for.</summary>
public class SyncScheduler(AppDbContext db, TimeProvider timeProvider, IOptions<ExternalSourcesOptions> options)
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task RequestDueRunsAsync(CancellationToken cancellationToken)
    {
        var sources = await db.Set<ExternalDataSource>()
            .AsNoTracking()
            .Where(s => s.DailyAt != null)
            .ToListAsync(cancellationToken);

        foreach (var source in sources.Where(s => options.Value.IsDownloadEnabled(s.Code)))
        {
            await RequestIfDueAsync(source, cancellationToken);
        }
    }

    private async Task RequestIfDueAsync(ExternalDataSource source, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var localNow = MexicoTime.ToLocal(now);
        var today = DateOnly.FromDateTime(localNow);

        var runs = db.Set<DataSyncRun>().AsNoTracking().Where(r => r.ExternalDataSourceId == source.Id);
        var attempts = await runs.Where(r => r.ScheduledFor == today).ToListAsync(cancellationToken);
        var next = SyncSchedule.NextAttempt(
            localNow,
            source.DailyAt!.Value,
            source.RetryCount,
            TimeSpan.FromMinutes(source.RetryIntervalMinutes),
            attempts.Select(a => new ScheduledAttempt(a.AttemptNumber!.Value, a.Status, MexicoTime.ToLocal(a.RequestedAt))).ToList());

        // A manual run in progress goes first; the scheduled attempt is created on a later tick.
        if (next is null
            || await runs.AnyAsync(r => r.Status == DataSyncStatus.Requested || r.Status == DataSyncStatus.Running, cancellationToken))
        {
            return;
        }

        db.Add(new DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = source.Id,
            Status = DataSyncStatus.Requested,
            RequestedAt = now,
            Trigger = SyncTrigger.Scheduled,
            ScheduledFor = today,
            AttemptNumber = next,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Another instance or a manual request got there first.
            db.ChangeTracker.Clear();
        }
    }
}