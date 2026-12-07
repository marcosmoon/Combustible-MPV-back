namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public enum DataSyncStatus
{
    Requested,
    Running,
    Succeeded,
    NoChanges,
    Failed,
}