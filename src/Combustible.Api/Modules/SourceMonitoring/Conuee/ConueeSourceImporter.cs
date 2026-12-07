using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.Conuee;

/// <summary>Adapts the VehicleReference catalog importer to a sync run: files, lock, transaction and error log.</summary>
public class ConueeSourceImporter(
    AppDbContext db,
    IConueeFileSource fileSource,
    ConueeCatalogImporter catalogImporter,
    IOptions<ExternalSourcesOptions> options) : ISourceImporter
{
    public const string LockResource = "sync:conuee";
    public const string LockBusyMessage = SourceLock.BusyMessage;
    public const string UploadSourceUrl = "upload";
    public const string DownloadDisabledMessage = "La descarga automática está deshabilitada; importa el archivo.";

    public string SourceCode => SourceCodes.Conuee;

    public async Task<SyncResult> ImportAsync(Guid runId, CancellationToken cancellationToken)
    {
        var files = await GetFilesAsync(runId, cancellationToken);
        if (files is null)
        {
            return SyncResult.Failed(DownloadDisabledMessage);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await SourceLock.TryAcquireAsync(db, LockResource, cancellationToken))
        {
            return SyncResult.Failed(LockBusyMessage);
        }

        ConueeImportResult staged;
        try
        {
            staged = await catalogImporter.StageAsync(files, runId, cancellationToken);
        }
        catch (InvalidCatalogFileException ex)
        {
            return SyncResult.Failed(ex.Message);
        }

        foreach (var row in staged.DiscardedRows)
        {
            db.Add(new DataSyncError
            {
                Id = Guid.NewGuid(),
                DataSyncRunId = runId,
                FileName = row.FileName,
                RowNumber = row.RowNumber,
                Reason = row.Reason,
                RawLine = row.RawLine,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var status = staged.VersionsCreated == 0 ? DataSyncStatus.NoChanges : DataSyncStatus.Succeeded;
        return new SyncResult(status, staged.TotalRows, staged.ImportedCount, staged.NotApplicableCount, staged.DiscardedCount, null);
    }

    /// <returns>The run's uploaded files, else the downloaded ones; null when there are none and download is disabled.</returns>
    private async Task<IReadOnlyList<ConueeFile>?> GetFilesAsync(Guid runId, CancellationToken cancellationToken)
    {
        var uploads = await db.Set<DataSyncUpload>()
            .AsNoTracking()
            .Where(u => u.DataSyncRunId == runId)
            .OrderBy(u => u.FileName)
            .ToListAsync(cancellationToken);
        if (uploads.Count > 0)
        {
            return uploads.Select(u => new ConueeFile(u.FileName, UploadSourceUrl, u.Content)).ToList();
        }

        return options.Value.Conuee.DownloadEnabled
            ? await fileSource.GetFilesAsync(cancellationToken)
            : null;
    }
}