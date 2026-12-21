namespace Combustible.Api.Modules.Fleet.Locations;

public record LocationResponse(
    Guid Id,
    string Name,
    string? State,
    string? Municipality,
    string? Address,
    bool Active,
    decimal? Latitude,
    decimal? Longitude,
    string? PlaceId);

public record SaveLocationRequest(
    string? Name,
    string? State,
    string? Municipality,
    string? Address,
    decimal? Latitude = null,
    decimal? Longitude = null,
    string? PlaceId = null);

/// <summary><c>false</c> deactivates the location; <c>true</c> reactivates it.</summary>
public record SetLocationStatusRequest(bool? Active);