namespace Combustible.Api.Modules.FuelLoads;

/// <summary>Controls in stage order: pre-authorization first, then reconciliation. The responses list them in this order.</summary>
public enum LoadControl
{
    Identity,
    Gps,
    OdometerPhoto,
    AmountCap,
    TankCapacity,
    FuelPrice,
    ExpectedConsumption,
    OdometerConsistency,
    ActualYield,
    Splitting,
    Schedule,
    TicketDuplicate,
    TicketAmount,
    TicketDeadline,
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
    Low,
}

/// <summary>Where a value used by a control comes from; stored as text so the history stays readable.</summary>
public enum LoadCheckValueOrigin
{
    Catalog,
    Adjusted,
    Ticket,
    Calculated,
    Station,
    Zone,
    ClientSettings,
    Vehicle,
    CompanyDefault,
    Capture,
    PreviousLoad,
    OtherLoad,
}

/// <summary>One value a control used (name, amount, unit and origin), saved with the check so history never changes.</summary>
public record LoadCheckValue(string Name, decimal Value, string Unit, LoadCheckValueOrigin Origin);

/// <summary>The result of one control for one fuel load; an alert is a check whose result is <c>Alert</c>.</summary>
public class LoadCheck
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public Guid FuelLoadId { get; init; }

    public LoadControl Control { get; init; }

    public LoadCheckResult Result { get; set; }

    /// <summary>Only set when the result is <c>Alert</c>.</summary>
    public LoadCheckSeverity? Severity { get; set; }

    /// <summary>Why the control could not be evaluated; required when the result is <c>NotEvaluated</c>.</summary>
    public string? Reason { get; set; }

    /// <summary>Human-readable comparison the control applied; null for checks saved before it existed.</summary>
    public string? Formula { get; set; }

    /// <summary>Values the control used with their origin; stored as JSON in <c>ValuesJson</c>, null when not recorded.</summary>
    public IReadOnlyList<LoadCheckValue>? Values { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
}