namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncError
{
    public const int RawLineMaxLength = 1000;

    public Guid Id { get; init; }

    public Guid DataSyncRunId { get; init; }

    public required string FileName { get; init; }

    public int RowNumber { get; init; }

    public required string Reason { get; init; }

    public string? RawLine { get; init; }
}