namespace Combustible.Api.Modules.Fleet.Routes;

public record RouteResponse(
    Guid Id,
    string Name,
    string Origin,
    string Destination,
    decimal DistanceKm,
    bool Active);

public record SaveRouteRequest(string? Name, string? Origin, string? Destination, decimal? DistanceKm);

/// <summary><c>false</c> deactivates the route; <c>true</c> reactivates it.</summary>
public record SetRouteStatusRequest(bool? Active);