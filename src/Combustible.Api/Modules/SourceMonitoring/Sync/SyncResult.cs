namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public record SyncResult(
    DataSyncStatus Status,
    int TotalRows,
    int ImportedCount,
    int NotApplicableCount,
    int DiscardedCount,
    string? ErrorMessage,
    string? Summary = null)
{
    public static SyncResult Failed(string message) => new(DataSyncStatus.Failed, 0, 0, 0, 0, message);

    public static SyncResult NoChanges() => new(DataSyncStatus.NoChanges, 0, 0, 0, 0, null);
}