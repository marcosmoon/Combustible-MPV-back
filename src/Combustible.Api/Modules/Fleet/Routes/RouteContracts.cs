namespace Combustible.Api.Modules.Fleet.Routes;

public record RouteResponse(
    Guid Id,
    string Name,
    Guid OriginId,
    string OriginName,
    Guid DestinationId,
    string DestinationName,
    decimal DistanceKm,
    int? EstimatedMinutes,
    bool Active);

/// <summary><c>Name</c> is optional: when blank it becomes "origin → destination".</summary>
public record SaveRouteRequest(string? Name, Guid? OriginId, Guid? DestinationId, decimal? DistanceKm, int? EstimatedMinutes);

/// <summary><c>false</c> deactivates the route; <c>true</c> reactivates it.</summary>
public record SetRouteStatusRequest(bool? Active);