namespace Combustible.Api.Modules.Fleet.Routes;

/// <summary>A named route of a company (origin and destination locations, distance and estimated time). Minimal catalog, not used by load controls yet.</summary>
public class FleetRoute
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string Name { get; set; }

    public Guid OriginId { get; set; }

    public Guid DestinationId { get; set; }

    public decimal DistanceKm { get; set; }

    public int? EstimatedMinutes { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}