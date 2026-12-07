namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncUpload
{
    public Guid Id { get; init; }

    public Guid DataSyncRunId { get; init; }

    public required string FileName { get; init; }

    public required byte[] Content { get; init; }
}