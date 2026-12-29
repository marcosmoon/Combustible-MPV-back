using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Modules.Alerts.ListAlerts;

/// <summary>
/// An alert is a <c>LoadCheck</c> with result <c>Alert</c> of an authorized load. <c>Informative</c> is true for the
/// pre-authorization controls: an authorized load only has them as alerts when the company runs them in informative mode.
/// An unauthorized load is a single alert (<c>Unauthorized</c>) whose <c>Reasons</c> are every control that alerted.
/// </summary>
public record AlertResponse(
    Guid CheckId,
    Guid LoadId,
    DateOnly LoadDate,
    TimeOnly LoadTime,
    Guid? VehicleId,
    string? VehiclePlate,
    Guid? DriverId,
    string? DriverName,
    LoadControl Control,
    LoadCheckSeverity Severity,
    bool Informative,
    string? Formula,
    IReadOnlyList<LoadCheckValue> Values,
    AlertReviewStatus Status,
    AlertReviewReason? ReviewReason,
    string? ReviewNote,
    DateTimeOffset? ReviewedAt,
    string? ReviewedBy,
    bool Unauthorized,
    IReadOnlyList<LoadControl> Reasons,
    string Description);

/// <summary>Body of <c>PUT /api/alerts/{checkId}/review</c>.</summary>
public record ReviewAlertRequest(AlertReviewReason? Reason, string? Note);