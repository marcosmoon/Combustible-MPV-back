namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>Whether the value of a vehicle comes from the catalog model or was adjusted for the vehicle.</summary>
public enum VehicleValueSource
{
    Catalog,
    Adjusted,
}

/// <summary>Whether the km per day is set on the vehicle or comes from the company default.</summary>
public enum VehicleKmPerDaySource
{
    Vehicle,
    CompanyDefault,
}

/// <summary><c>KmPerDay</c> is the value set on the vehicle (<c>null</c> when it uses the company default).</summary>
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
    decimal? KmPerDay,
    decimal EffectiveKmPerDay,
    VehicleKmPerDaySource KmPerDaySource,
    bool Active);

public record CreateVehicleRequest(string? Plate, Guid? VehicleModelId);

/// <summary>Omit or send <c>null</c> in <c>KmPerDay</c> to fall back to the company default.</summary>
public record UpdateVehicleRequest(decimal? TankLiters, decimal? CombinedKmPerLiter, decimal? KmPerDay);

/// <summary><c>false</c> deactivates the vehicle so it stops being evaluated; <c>true</c> reactivates it.</summary>
public record SetVehicleStatusRequest(bool? Active);