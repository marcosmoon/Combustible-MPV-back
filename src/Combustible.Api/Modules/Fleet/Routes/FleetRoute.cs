namespace Combustible.Api.Modules.Fleet.Routes;

/// <summary>A named route of a company (origin, destination and distance). Minimal catalog, not used by load controls yet.</summary>
public class FleetRoute
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string Name { get; set; }

    public required string Origin { get; set; }

    public required string Destination { get; set; }

    public decimal DistanceKm { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}