namespace Combustible.Api.Modules.Fleet.Routes;

/// <summary>A named route of a company (origin and destination locations, distance and estimated time). Stops and calculated legs live in <see cref="RouteStop"/> and <see cref="RouteLeg"/>.</summary>
public class FleetRoute
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string Name { get; set; }

    public Guid OriginId { get; set; }

    public Guid DestinationId { get; set; }

    public decimal DistanceKm { get; set; }

    public int? EstimatedMinutes { get; set; }

    public RouteDataSource DistanceSource { get; set; }

    /// <summary>Sum of the leg tolls; null when any leg has an unknown price or the route was captured by hand.</summary>
    public decimal? TollAmount { get; set; }

    public DateTimeOffset? CalculatedAt { get; set; }

    /// <summary>Toll roads setting used in the last calculation.</summary>
    public bool AvoidedTolls { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}