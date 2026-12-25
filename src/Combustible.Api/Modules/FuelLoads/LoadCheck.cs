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

/// <summary>Review state of an alert: only meaningful when the check result is <c>Alert</c>. Written by the Alerts module.</summary>
public enum AlertReviewStatus
{
    Open,
    Reviewed,
}

/// <summary>
/// Why a dispatcher closed an alert. <c>ConfirmedDeviation</c> is a real problem (it keeps counting as loss and as a hit of
/// the hypothesis); <c>Justified</c> and <c>DataError</c> take the alert out of the estimated loss.
/// </summary>
public enum AlertReviewReason
{
    ConfirmedDeviation,
    Justified,
    DataError,
}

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

    /// <summary><c>Open</c> until a dispatcher reviews the alert; always <c>Open</c> when the result is not <c>Alert</c>.</summary>
    public AlertReviewStatus ReviewStatus { get; private set; }

    /// <summary>Set exactly when the alert is <c>Reviewed</c>.</summary>
    public AlertReviewReason? ReviewReason { get; private set; }

    public string? ReviewNote { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? ReviewedBy { get; private set; }

    /// <summary>
    /// Stores the outcome of a (re-)evaluation. A review survives while the check stays an alert; once the control no longer
    /// alerts there is nothing left to review, so the review is cleared.
    /// </summary>
    public void Apply(ControlOutcome outcome)
    {
        Result = outcome.Result;
        Severity = outcome.Severity;
        Reason = outcome.Reason;
        Formula = outcome.Formula;
        Values = outcome.Values;
        if (outcome.Result != LoadCheckResult.Alert)
        {
            Reopen();
        }
    }

    public void MarkReviewed(AlertReviewReason reason, string? note, string reviewedBy, DateTimeOffset reviewedAt)
    {
        ReviewStatus = AlertReviewStatus.Reviewed;
        ReviewReason = reason;
        ReviewNote = note;
        ReviewedBy = reviewedBy;
        ReviewedAt = reviewedAt;
    }

    public void Reopen()
    {
        ReviewStatus = AlertReviewStatus.Open;
        ReviewReason = null;
        ReviewNote = null;
        ReviewedBy = null;
        ReviewedAt = null;
    }
}