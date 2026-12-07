namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

public record VehicleModelResponse(
    Guid Id,
    string Brand,
    string Model,
    int Year,
    Guid FuelTypeId,
    string FuelTypeName,
    decimal CombinedKmPerLiter,
    decimal TankLiters,
    VehicleModelOrigin Origin,
    Guid? VehicleReferenceDataId,
    IReadOnlyList<Guid> AllowedFuelTypeIds,
    string? ConueeVersionFileName);

public record CreateFromConueeRequest(Guid? VehicleReferenceDataId, Guid? FuelTypeId, decimal? TankLiters);

public record VehicleModelRequest(
    string? Brand,
    string? Model,
    int? Year,
    Guid? FuelTypeId,
    decimal? CombinedKmPerLiter,
    decimal? TankLiters);

public enum OutcomeStatus
{
    Ok,
    Created,
    NotFound,
    Invalid,
    BadRequest,
    Conflict,
}

/// <summary>Result of a service call; the controller only maps it to an HTTP response.</summary>
public record Outcome<T>(
    OutcomeStatus Status,
    T? Value = default,
    string? Message = null,
    IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public static Outcome<T> Ok(T value) => new(OutcomeStatus.Ok, value);

    public static Outcome<T> Created(T value) => new(OutcomeStatus.Created, value);

    public static Outcome<T> NotFound(string message) => new(OutcomeStatus.NotFound, Message: message);

    public static Outcome<T> BadRequest(string message) => new(OutcomeStatus.BadRequest, Message: message);

    public static Outcome<T> Conflict(string message) => new(OutcomeStatus.Conflict, Message: message);

    public static Outcome<T> Invalid(IReadOnlyDictionary<string, string[]> errors) => new(OutcomeStatus.Invalid, Errors: errors);
}