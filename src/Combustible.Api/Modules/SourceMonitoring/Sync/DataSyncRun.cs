namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncRun
{
    public Guid Id { get; init; }

    public Guid ExternalDataSourceId { get; init; }

    public DataSyncStatus Status { get; set; }

    public DateTimeOffset RequestedAt { get; init; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public int TotalRows { get; set; }

    public int ImportedCount { get; set; }

    public int NotApplicableCount { get; set; }

    public int DiscardedCount { get; set; }

    public string? ErrorMessage { get; set; }

    /// <summary>Source-specific outcome shown to the user.</summary>
    public string? Summary { get; set; }

    public SyncTrigger Trigger { get; init; }

    /// <summary>Mexico City date a scheduled run belongs to.</summary>
    public DateOnly? ScheduledFor { get; init; }

    public int? AttemptNumber { get; init; }
}