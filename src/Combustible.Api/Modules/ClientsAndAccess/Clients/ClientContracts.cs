namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public record ClientResponse(Guid Id, string ExternalId, string Name, DateTimeOffset ActivatedAt, string CountryCode);

public record AvailableCompanyResponse(string ExternalId, string Name, string? Rfc);

public record ActivateClientRequest(string? ExternalId);

public record ClientSettingsResponse(
    Guid ClientId,
    string ClientName,
    decimal PerformanceTolerancePercent,
    decimal PriceTolerancePercent,
    decimal DefaultKmPerDay,
    decimal SplittingWindowHours,
    int RestrictedHoursStart,
    int RestrictedHoursEnd,
    decimal CapMarginPercent,
    decimal DefaultDistanceKm,
    int TicketDeadlineDays,
    decimal TicketAmountTolerancePercent,
    ControlMode IdentityMode,
    ControlMode AmountCapMode,
    ControlMode GpsMode,
    ControlMode OdometerPhotoMode,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    bool AllowTollRoads,
    decimal? FixedPricePerLiter,
    decimal DeviationMarginPercent);

/// <remarks><c>FixedPricePerLiter</c> is replaced on every update: null goes back to the zone price.</remarks>
public record UpdateClientSettingsRequest(
    decimal? PerformanceTolerancePercent,
    decimal? PriceTolerancePercent,
    decimal? DefaultKmPerDay,
    decimal? SplittingWindowHours,
    int? RestrictedHoursStart,
    int? RestrictedHoursEnd,
    decimal? CapMarginPercent,
    decimal? DefaultDistanceKm,
    int? TicketDeadlineDays,
    decimal? TicketAmountTolerancePercent,
    ControlMode? IdentityMode,
    ControlMode? AmountCapMode,
    ControlMode? GpsMode,
    ControlMode? OdometerPhotoMode,
    bool? AllowTollRoads = null,
    decimal? FixedPricePerLiter = null,
    decimal? DeviationMarginPercent = null);

public enum ActivateClientStatus
{
    Created,
    Invalid,
    Conflict,
}

public sealed record ActivateClientOutcome(
    ActivateClientStatus Status,
    ClientResponse? Client = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Message = null)
{
    public static ActivateClientOutcome Created(ClientResponse client) => new(ActivateClientStatus.Created, client);

    public static ActivateClientOutcome Invalid(IReadOnlyDictionary<string, string[]> errors) => new(ActivateClientStatus.Invalid, Errors: errors);

    public static ActivateClientOutcome Conflict(string message) => new(ActivateClientStatus.Conflict, Message: message);
}

public enum UpdateClientSettingsStatus
{
    Updated,
    Invalid,
    NotFound,
}

public sealed record UpdateClientSettingsOutcome(
    UpdateClientSettingsStatus Status,
    ClientSettingsResponse? Settings = null,
    IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public static UpdateClientSettingsOutcome Updated(ClientSettingsResponse settings) => new(UpdateClientSettingsStatus.Updated, settings);

    public static UpdateClientSettingsOutcome Invalid(IReadOnlyDictionary<string, string[]> errors) => new(UpdateClientSettingsStatus.Invalid, Errors: errors);

    public static UpdateClientSettingsOutcome NotFound() => new(UpdateClientSettingsStatus.NotFound);
}