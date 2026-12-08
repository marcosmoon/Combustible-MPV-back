using Combustible.Api.Modules.SourceMonitoring.Sync;

namespace Combustible.Api.Modules.SourceMonitoring.ExternalSources;

public record RunResponse(
    Guid Id,
    string SourceCode,
    DataSyncStatus Status,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int TotalRows,
    int ImportedCount,
    int NotApplicableCount,
    int DiscardedCount,
    string? ErrorMessage,
    string? Summary)
{
    public static RunResponse From(DataSyncRun run, string sourceCode) => new(
        run.Id,
        sourceCode,
        run.Status,
        run.RequestedAt,
        run.StartedAt,
        run.FinishedAt,
        run.TotalRows,
        run.ImportedCount,
        run.NotApplicableCount,
        run.DiscardedCount,
        run.ErrorMessage,
        run.Summary);
}

public record ExternalSourceResponse(
    string Code,
    string Name,
    bool CanDownload,
    bool CanUpload,
    TimeOnly? DailyAt,
    RunResponse? LastRun,
    RunResponse? LastSuccess,
    DateOnly? PublishedOn,
    int? CatalogYear);

public record SyncErrorResponse(Guid Id, string FileName, int RowNumber, string Reason, string? RawLine);