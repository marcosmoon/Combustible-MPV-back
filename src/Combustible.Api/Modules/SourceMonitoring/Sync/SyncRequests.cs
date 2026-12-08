using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.Cne;
using Combustible.Api.Modules.SourceMonitoring.Conuee;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public record UploadedFile(string FileName, long Length, Stream Content);

public record SyncRequestError(int StatusCode, string Title, string Detail);

/// <summary>Either the accepted (new or already active) run, or the reason it was rejected.</summary>
public record SyncRequestResult(RunResponse? Run, SyncRequestError? Error)
{
    public static SyncRequestResult Accepted(RunResponse run) => new(run, null);

    public static SyncRequestResult Rejected(int statusCode, string title, string detail) =>
        new(null, new SyncRequestError(statusCode, title, detail));
}

/// <summary>Rules for asking a source to sync, by download or by uploaded file.</summary>
public class SyncRequests(AppDbContext db, TimeProvider timeProvider, IOptions<ExternalSourcesOptions> options)
{
    public const int MaxUploadBytes = 10 * 1024 * 1024;

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public static bool AcceptsUploads(string sourceCode) => sourceCode == SourceCodes.Conuee;

    public async Task<SyncRequestResult> RequestDownloadAsync(string code, CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(code, cancellationToken);
        if (source is null)
        {
            return SourceNotFound(code);
        }

        if (!options.Value.IsDownloadEnabled(source.Code))
        {
            return SyncRequestResult.Rejected(
                StatusCodes.Status409Conflict,
                "Descarga deshabilitada",
                source.Code switch
                {
                    SourceCodes.Conuee => ConueeSourceImporter.DownloadDisabledMessage,
                    SourceCodes.Cne => CneSourceImporter.DownloadDisabledMessage,
                    _ => "La fuente no admite descarga.",
                });
        }

        return await CreateRunAsync(source, upload: null, cancellationToken);
    }

    public async Task<SyncRequestResult> RequestUploadAsync(string code, UploadedFile? file, CancellationToken cancellationToken)
    {
        var source = await FindSourceAsync(code, cancellationToken);
        if (source is null)
        {
            return SourceNotFound(code);
        }

        if (!AcceptsUploads(source.Code))
        {
            return BadUpload("La fuente no admite archivos.");
        }

        var invalid = ValidateConueeUpload(file);
        return invalid is not null ? BadUpload(invalid) : await CreateRunAsync(source, file, cancellationToken);
    }

    private async Task<SyncRequestResult> CreateRunAsync(ExternalDataSource source, UploadedFile? upload, CancellationToken cancellationToken)
    {
        var active = await FindActiveRunAsync(source.Id, cancellationToken);
        if (active is not null)
        {
            return SyncRequestResult.Accepted(RunResponse.From(active, source.Code));
        }

        var run = new DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = source.Id,
            Status = DataSyncStatus.Requested,
            RequestedAt = timeProvider.GetUtcNow(),
        };
        db.Add(run);
        if (upload is not null)
        {
            await using var buffer = new MemoryStream();
            await upload.Content.CopyToAsync(buffer, cancellationToken);
            db.Add(new DataSyncUpload
            {
                Id = Guid.NewGuid(),
                DataSyncRunId = run.Id,
                FileName = Path.GetFileName(upload.FileName),
                Content = buffer.ToArray(),
            });
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsActiveRunConflict(ex))
        {
            // A concurrent request created the active run first: answer with that one.
            db.ChangeTracker.Clear();
            var winner = await FindActiveRunAsync(source.Id, cancellationToken)
                ?? throw new InvalidOperationException("Active run conflict without an active run.", ex);
            return SyncRequestResult.Accepted(RunResponse.From(winner, source.Code));
        }

        return SyncRequestResult.Accepted(RunResponse.From(run, source.Code));
    }

    private static bool IsActiveRunConflict(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation } sql
        && sql.Message.Contains(DataSyncRunConfiguration.ActiveRunIndexName, StringComparison.Ordinal);

    private static string? ValidateConueeUpload(UploadedFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return "El archivo está vacío o no se envió en el campo 'file'.";
        }

        if (file.Length > MaxUploadBytes)
        {
            return "El archivo excede el tamaño máximo de 10 MB.";
        }

        var fileName = Path.GetFileName(file.FileName);
        if (!fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return "El archivo debe tener extensión .csv.";
        }

        return ConueeCsvReader.IsValidFileName(fileName)
            ? null
            : "El nombre del archivo debe tener el formato catalogo_rendimientos_AAAA.csv.";
    }

    private static SyncRequestResult BadUpload(string detail) =>
        SyncRequestResult.Rejected(StatusCodes.Status400BadRequest, "Archivo inválido", detail);

    private static SyncRequestResult SourceNotFound(string code) =>
        SyncRequestResult.Rejected(StatusCodes.Status404NotFound, "Fuente no encontrada", $"No existe la fuente '{code}'.");

    private Task<ExternalDataSource?> FindSourceAsync(string code, CancellationToken cancellationToken) =>
        db.Set<ExternalDataSource>().AsNoTracking().FirstOrDefaultAsync(s => s.Code == code, cancellationToken);

    private Task<DataSyncRun?> FindActiveRunAsync(Guid sourceId, CancellationToken cancellationToken) =>
        db.Set<DataSyncRun>().AsNoTracking().FirstOrDefaultAsync(
            r => r.ExternalDataSourceId == sourceId
                && (r.Status == DataSyncStatus.Requested || r.Status == DataSyncStatus.Running),
            cancellationToken);
}