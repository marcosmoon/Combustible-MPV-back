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
    bool Active,
    RouteDataSource DistanceSource,
    decimal? TollAmount,
    DateTimeOffset? CalculatedAt,
    IReadOnlyList<RouteStopResponse> Stops,
    IReadOnlyList<RouteLegResponse> Legs);

public record RouteStopResponse(Guid LocationId, string LocationName, bool Overnight);

public record RouteLegResponse(
    string FromName,
    string ToName,
    decimal DistanceKm,
    int Minutes,
    decimal? TollAmount,
    RouteDataSource TollSource);

public record RouteStopRequest(Guid? LocationId, bool Overnight = false);

/// <summary>
/// <c>Name</c> is optional: when blank it becomes "origin → destination". With <c>Calculate</c> the
/// distance, time and tolls come from the route provider; otherwise <c>DistanceKm</c> is captured by hand.
/// <c>LegTolls</c> overrides the toll of a leg by position (null keeps the provider's).
/// </summary>
public record SaveRouteRequest(
    string? Name,
    Guid? OriginId,
    Guid? DestinationId,
    decimal? DistanceKm,
    int? EstimatedMinutes,
    IReadOnlyList<RouteStopRequest>? Stops = null,
    bool Calculate = false,
    IReadOnlyList<decimal?>? LegTolls = null);

/// <summary><c>false</c> deactivates the route; <c>true</c> reactivates it.</summary>
public record SetRouteStatusRequest(bool? Active);

public record RoutePreviewRequest(
    Guid? OriginId,
    Guid? DestinationId,
    IReadOnlyList<RouteStopRequest>? Stops = null,
    Guid? VehicleId = null);

public enum FuelPriceOrigin
{
    CompanyFixed,
    Zone,
}

/// <summary>Fuel estimate of a vehicle. Price and cost are null when there is no reference price.</summary>
public record FuelEstimateResponse(
    decimal KmPerLiter,
    decimal Liters,
    decimal? PricePerLiter,
    FuelPriceOrigin? PriceOrigin,
    decimal? FuelCost);

public record RoutePreviewResponse(
    decimal DistanceKm,
    int Minutes,
    decimal? TollAmount,
    IReadOnlyList<RouteLegResponse> Legs,
    FuelEstimateResponse? Fuel);