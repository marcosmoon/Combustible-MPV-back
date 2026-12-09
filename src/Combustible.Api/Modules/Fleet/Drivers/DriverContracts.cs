namespace Combustible.Api.Modules.Fleet.Drivers;

/// <summary>A corporate user of the company who is not a driver yet.</summary>
public record AvailableDriverResponse(string CorporateUserId, string Name, string? Email);

/// <summary><c>InactiveInCorporate</c>: the user is no longer an active administrator or user of the company in the corporate directory.</summary>
public record DriverResponse(
    Guid Id,
    string CorporateUserId,
    string Name,
    string? Email,
    IReadOnlyList<string> CardNumbers,
    Guid? VehicleId,
    string? VehiclePlate,
    bool MissingCard,
    bool MissingVehicle,
    bool InactiveInCorporate);

public record CreateDriverRequest(string? CorporateUserId);

/// <summary>A null <c>VehicleId</c> clears the usual vehicle.</summary>
public record SetDriverVehicleRequest(Guid? VehicleId);