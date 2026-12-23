using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring;

/// <summary>
/// Degraded when a scheduled source stopped bringing data: its last finished run failed, or it has not succeeded for
/// <see cref="MaxAge"/>. The API keeps working with the data it has, so it is never unhealthy for this. The source and the
/// reason go to the log; <c>/health</c> is anonymous and only answers the status.
/// </summary>
public class SourcesHealthCheck(AppDbContext db, IOptions<ExternalSourcesOptions> options, TimeProvider timeProvider) : IHealthCheck
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(48);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var scheduled = await db.Set<ExternalDataSource>()
            .AsNoTracking()
            .Where(s => s.DailyAt != null)
            .ToListAsync(cancellationToken);
        var problems = new List<string>();
        foreach (var source in scheduled.Where(s => options.Value.IsDownloadEnabled(s.Code)))
        {
            var finished = db.Set<DataSyncRun>()
                .AsNoTracking()
                .Where(r => r.ExternalDataSourceId == source.Id && r.Status != DataSyncStatus.Requested && r.Status != DataSyncStatus.Running)
                .OrderByDescending(r => r.RequestedAt);
            var last = await finished.FirstOrDefaultAsync(cancellationToken);
            var lastSuccess = await finished.Where(r => r.Status != DataSyncStatus.Failed).FirstOrDefaultAsync(cancellationToken);

            if (last?.Status == DataSyncStatus.Failed)
            {
                problems.Add($"{source.Code}: la última sincronización falló.");
            }
            else if (lastSuccess is null || timeProvider.GetUtcNow() - lastSuccess.RequestedAt > MaxAge)
            {
                problems.Add($"{source.Code}: sin sincronización exitosa en {MaxAge.TotalHours:0} horas.");
            }
        }

        return problems.Count == 0 ? HealthCheckResult.Healthy() : HealthCheckResult.Degraded(string.Join(' ', problems));
    }
}