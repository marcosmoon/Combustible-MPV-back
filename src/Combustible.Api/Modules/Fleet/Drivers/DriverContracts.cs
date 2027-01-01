namespace Combustible.Api.Modules.Fleet.Drivers;

/// <summary>A corporate user of the company who is not a driver yet.</summary>
public record AvailableDriverResponse(string CorporateUserId, string Name, string? Email);

/// <summary>
/// <c>CardNumbers</c>: active corporate cards of the user. <c>CardNumber</c>: the assigned one.
/// <c>MissingCard</c>: no card assigned, or the assigned card is no longer active in the corporate directory.
/// <c>InactiveInCorporate</c>: the user is no longer an active administrator or user of the company in the corporate directory.
/// </summary>
public record DriverResponse(
    Guid Id,
    string CorporateUserId,
    string Name,
    string? Email,
    IReadOnlyList<string> CardNumbers,
    string? CardNumber,
    Guid? VehicleId,
    string? VehiclePlate,
    bool MissingCard,
    bool MissingVehicle,
    bool InactiveInCorporate,
    bool HasAppAccess);

/// <summary>Credentials of a new app account; the password is temporary and shown only once.</summary>
public record DriverAppAccessResponse(string Email, string TemporaryPassword);

public record CreateDriverRequest(string? CorporateUserId);

/// <summary>A null <c>VehicleId</c> clears the usual vehicle; a null <c>CardNumber</c> clears the assigned card.</summary>
public record SetDriverAssignmentRequest(Guid? VehicleId, string? CardNumber);