namespace Combustible.Api.Modules.SourceMonitoring.ExternalSources;

public class ExternalDataSource
{
    public static readonly Guid ConueeId = new("c0a0e000-0000-0000-0000-000000000001");

    public static readonly Guid CneId = new("c0a0e000-0000-0000-0000-000000000002");

    public static readonly Guid InegiMgnId = new("c0a0e000-0000-0000-0000-000000000003");

    public Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }

    /// <summary>Mexico City time of the daily run; null for manual-only sources.</summary>
    public TimeOnly? DailyAt { get; init; }

    public int RetryCount { get; init; }

    public int RetryIntervalMinutes { get; init; }
}