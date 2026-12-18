using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.ExternalSources;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/external-sources")]
public class ExternalSourcesController(AppDbContext db, SyncRequests syncRequests, IOptions<ExternalSourcesOptions> options)
    : ControllerBase
{
    private const int MaxPageSize = 200;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ExternalSourceResponse>>> List(CancellationToken cancellationToken)
    {
        var rows = await db.Set<ExternalDataSource>()
            .AsNoTracking()
            .OrderBy(s => s.Code)
            .Select(s => new
            {
                s.Code,
                s.Name,
                s.DailyAt,
                LastRun = db.Set<DataSyncRun>()
                    .Where(r => r.ExternalDataSourceId == s.Id)
                    .OrderByDescending(r => r.RequestedAt)
                    .FirstOrDefault(),
                LastSuccess = db.Set<DataSyncRun>()
                    .Where(r => r.ExternalDataSourceId == s.Id
                        && (r.Status == DataSyncStatus.Succeeded || r.Status == DataSyncStatus.NoChanges))
                    .OrderByDescending(r => r.RequestedAt)
                    .FirstOrDefault(),
                LastChange = db.Set<DataSyncRun>()
                    .Where(r => r.ExternalDataSourceId == s.Id && r.Status == DataSyncStatus.Succeeded)
                    .OrderByDescending(r => r.RequestedAt)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        // Newest catalog year, not the last file imported: an older year can be uploaded afterwards.
        var conueeYear = await db.Set<VehicleCatalogVersion>()
            .MaxAsync(v => (int?)v.Year, cancellationToken);

        return rows
            .Where(r => IsMonitorable(r.Code, r.DailyAt))
            .Select(r => new ExternalSourceResponse(
                r.Code,
                r.Name,
                options.Value.IsDownloadEnabled(r.Code),
                SyncRequests.AcceptsUploads(r.Code),
                r.DailyAt,
                r.LastRun is null ? null : RunResponse.From(r.LastRun, r.Code),
                r.LastSuccess is null ? null : RunResponse.From(r.LastSuccess, r.Code),
                PublishedOn(r.Code, r.LastChange),
                r.Code == SourceCodes.Conuee ? conueeYear : null))
            .ToList();
    }

    [HttpPost("{code}/sync")]
    public async Task<ActionResult<RunResponse>> RequestSync(string code, CancellationToken cancellationToken) =>
        ToActionResult(code, await syncRequests.RequestDownloadAsync(code, cancellationToken));

    [HttpPost("{code}/uploads")]
    [RequestSizeLimit(SyncRequests.MaxUploadBytes)]
    public async Task<ActionResult<RunResponse>> UploadFile(string code, IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        var upload = file is null ? null : new UploadedFile(file.FileName, file.Length, content!);
        return ToActionResult(code, await syncRequests.RequestUploadAsync(code, upload, cancellationToken));
    }

    [HttpGet("{code}/runs/{id:guid}")]
    public async Task<ActionResult<RunResponse>> GetRun(string code, Guid id, CancellationToken cancellationToken)
    {
        var run = await FindRunAsync(code, id, cancellationToken);
        return run is null ? RunNotFound(id) : RunResponse.From(run, code);
    }

    [HttpGet("{code}/runs/{id:guid}/errors")]
    public async Task<ActionResult<PagedResponse<SyncErrorResponse>>> ListErrors(
        string code,
        Guid id,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (await FindRunAsync(code, id, cancellationToken) is null)
        {
            return RunNotFound(id);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var query = db.Set<DataSyncError>().AsNoTracking().Where(e => e.DataSyncRunId == id);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(e => e.FileName).ThenBy(e => e.RowNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new SyncErrorResponse(e.Id, e.FileName, e.RowNumber, e.Reason, e.RawLine))
            .ToListAsync(cancellationToken);
        return new PagedResponse<SyncErrorResponse>(items, page, pageSize, total);
    }

    /// <summary>Only sources a superadmin can monitor or request from this screen (not the INEGI reference load).</summary>
    private bool IsMonitorable(string code, TimeOnly? dailyAt) =>
        dailyAt is not null || options.Value.IsDownloadEnabled(code) || SyncRequests.AcceptsUploads(code);

    /// <summary>The CNE feed has no publication date: the cut is the last run that actually changed its data.</summary>
    private static DateOnly? PublishedOn(string code, DataSyncRun? lastChange) =>
        code == SourceCodes.Cne && lastChange?.FinishedAt is { } finishedAt
            ? DateOnly.FromDateTime(MexicoTime.ToLocal(finishedAt))
            : null;

    private ActionResult<RunResponse> ToActionResult(string code, SyncRequestResult result) =>
        result switch
        {
            { Run: { } run } => Accepted($"/api/external-sources/{code}/runs/{run.Id}", run),
            { Error: { } error } => Problem(statusCode: error.StatusCode, title: error.Title, detail: error.Detail),
            _ => throw new InvalidOperationException("Empty sync request result."),
        };

    private async Task<DataSyncRun?> FindRunAsync(string code, Guid id, CancellationToken cancellationToken)
    {
        var source = await db.Set<ExternalDataSource>().AsNoTracking().FirstOrDefaultAsync(s => s.Code == code, cancellationToken);
        return source is null
            ? null
            : await db.Set<DataSyncRun>().AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id && r.ExternalDataSourceId == source.Id, cancellationToken);
    }

    private ObjectResult RunNotFound(Guid id) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Sincronización no encontrada", detail: $"No existe la sincronización '{id}'.");
}