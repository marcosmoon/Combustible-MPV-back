namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>Whether the value of a vehicle comes from the catalog model or was adjusted for the vehicle.</summary>
public enum VehicleValueSource
{
    Catalog,
    Adjusted,
}

public record VehicleResponse(
    Guid Id,
    string Plate,
    Guid VehicleModelId,
    string Brand,
    string Model,
    int Year,
    Guid FuelTypeId,
    string FuelTypeName,
    decimal TankLiters,
    VehicleValueSource TankSource,
    decimal CombinedKmPerLiter,
    VehicleValueSource PerformanceSource,
    bool Active);

public record CreateVehicleRequest(string? Plate, Guid? VehicleModelId);

public record UpdateVehicleRequest(decimal? TankLiters, decimal? CombinedKmPerLiter);