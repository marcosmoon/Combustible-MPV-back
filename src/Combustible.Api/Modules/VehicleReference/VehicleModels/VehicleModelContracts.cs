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