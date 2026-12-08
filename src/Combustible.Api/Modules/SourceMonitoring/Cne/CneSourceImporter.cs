using System.Globalization;

using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.StationsAndPrices.PriceImport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.Cne;

/// <summary>Adapts the StationsAndPrices importer to a sync run: download, lock, transaction and error log.</summary>
public class CneSourceImporter(
    AppDbContext db,
    ICneFileSource fileSource,
    CnePriceImporter priceImporter,
    IOptions<ExternalSourcesOptions> options) : ISourceImporter
{
    public const string LockResource = "sync:cne";
    public const string DownloadDisabledMessage = "La descarga de CNE está deshabilitada.";

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-MX");

    public string SourceCode => SourceCodes.Cne;

    public async Task<SyncResult> ImportAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (!options.Value.Cne.DownloadEnabled)
        {
            return SyncResult.Failed(DownloadDisabledMessage);
        }

        var files = await fileSource.GetFilesAsync(cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await SourceLock.TryAcquireAsync(db, LockResource, cancellationToken))
        {
            return SyncResult.Failed(SourceLock.BusyMessage);
        }

        CneImportResult imported;
        try
        {
            imported = await priceImporter.ApplyAsync(files, runId, cancellationToken);
        }
        catch (InvalidCneFileException ex)
        {
            return SyncResult.Failed(ex.Message);
        }

        foreach (var row in imported.Discarded)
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

        var changes = imported.StationsAdded + imported.StationsUpdated + imported.PricesAdded + imported.StationsLocated;
        return new SyncResult(
            changes == 0 ? DataSyncStatus.NoChanges : DataSyncStatus.Succeeded,
            imported.StationRows + imported.PriceRows,
            changes,
            NotApplicableCount: 0,
            imported.Discarded.Count,
            ErrorMessage: null,
            Summarize(imported));
    }

    private static string Summarize(CneImportResult result)
    {
        var summary = string.Create(
            Culture,
            $"Estaciones: {result.StationRows:N0} ({result.StationsAdded:N0} nuevas, {result.StationsUpdated:N0} actualizadas) · Precios: {result.PriceRows:N0} ({result.PricesAdded:N0} nuevos)");
        return result.StationsLocated == 0
            ? summary
            : $"{summary} · Ubicación actualizada: {result.StationsLocated:N0}";
    }
}