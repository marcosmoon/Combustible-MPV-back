using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

/// <summary>Takes the oldest Requested run, executes the source importer and stores the outcome.</summary>
public class SyncRunProcessor(
    AppDbContext db,
    IEnumerable<ISourceImporter> importers,
    TimeProvider timeProvider,
    ILogger<SyncRunProcessor> logger)
{
    private const int ErrorMessageMaxLength = 1000;
    private const string CancelledMessage = "Cancelada: el servicio se detuvo.";
    private const string InterruptedMessage = "Interrumpida: el servicio se detuvo durante la sincronización.";
    private const string UnexpectedMessage = "Error inesperado durante la sincronización.";

    /// <returns>True when a run was processed.</returns>
    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var run = await db.Set<DataSyncRun>()
            .AsNoTracking()
            .Where(r => r.Status == DataSyncStatus.Requested)
            .OrderBy(r => r.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            return false;
        }

        // Claim atomically so two workers (or instances) never run the same request.
        var startedAt = timeProvider.GetUtcNow();
        var claimed = await db.Set<DataSyncRun>()
            .Where(r => r.Id == run.Id && r.Status == DataSyncStatus.Requested)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, DataSyncStatus.Running).SetProperty(r => r.StartedAt, startedAt),
                cancellationToken);
        if (claimed == 0)
        {
            return true;
        }

        SyncResult result;
        try
        {
            result = await ExecuteAsync(run, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await FinishAsync(run.Id, SyncResult.Failed(CancelledMessage));
            throw;
        }

        await FinishAsync(run.Id, result);
        return true;
    }

    /// <summary>Marks as Failed the runs left Running by a previous process. Requested runs stay for the worker.</summary>
    public async Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await db.Set<DataSyncRun>()
            .Where(r => r.Status == DataSyncStatus.Running)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, DataSyncStatus.Failed)
                    .SetProperty(r => r.ErrorMessage, InterruptedMessage)
                    .SetProperty(r => r.FinishedAt, now),
                cancellationToken);
    }

    private async Task FinishAsync(Guid runId, SyncResult result)
    {
        // The importer shares this DbContext: drop anything it left tracked (e.g. staged rows of a failed
        // save) so the terminal status is the only change we persist.
        db.ChangeTracker.Clear();
        var run = await db.Set<DataSyncRun>().SingleAsync(r => r.Id == runId, CancellationToken.None);

        run.Status = result.Status;
        run.TotalRows = result.TotalRows;
        run.ImportedCount = result.ImportedCount;
        run.NotApplicableCount = result.NotApplicableCount;
        run.DiscardedCount = result.DiscardedCount;
        run.ErrorMessage = Truncate(result.ErrorMessage);
        run.Summary = result.Summary;
        run.FinishedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<SyncResult> ExecuteAsync(DataSyncRun run, CancellationToken cancellationToken)
    {
        try
        {
            var code = await db.Set<ExternalDataSource>()
                .Where(s => s.Id == run.ExternalDataSourceId)
                .Select(s => s.Code)
                .SingleAsync(cancellationToken);
            var importer = importers.SingleOrDefault(i => i.SourceCode == code);
            return importer is null
                ? SyncResult.Failed($"No hay importador para la fuente '{code}'.")
                : await importer.ImportAsync(run.Id, cancellationToken);
        }
        catch (SyncFailedException ex)
        {
            return SyncResult.Failed(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Sync run {RunId} failed", run.Id);
            return SyncResult.Failed(UnexpectedMessage);
        }
    }

    private static string? Truncate(string? message) =>
        message is { Length: > ErrorMessageMaxLength } ? message[..ErrorMessageMaxLength] : message;
}