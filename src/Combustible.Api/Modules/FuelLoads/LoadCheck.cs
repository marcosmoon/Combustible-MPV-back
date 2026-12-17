namespace Combustible.Api.Modules.FuelLoads;

public enum LoadControl
{
    TankCapacity,
    FuelPrice,
    ExpectedConsumption,
}

public enum LoadCheckResult
{
    Passed,
    Alert,
    NotEvaluated,
}

public enum LoadCheckSeverity
{
    Critical,
    Medium,
}

/// <summary>The result of one control for one fuel load; an alert is a check whose result is <c>Alert</c>.</summary>
public class LoadCheck
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public Guid FuelLoadId { get; init; }

    public LoadControl Control { get; init; }

    public LoadCheckResult Result { get; init; }

    /// <summary>Only set when the result is <c>Alert</c>.</summary>
    public LoadCheckSeverity? Severity { get; init; }

    /// <summary>Why the control could not be evaluated; required when the result is <c>NotEvaluated</c>.</summary>
    public string? Reason { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}