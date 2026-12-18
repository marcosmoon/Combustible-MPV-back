namespace Combustible.Api.Modules.Fleet.Locations;

/// <summary>A named place of a company (plant, depot, city) used as origin or destination of routes.</summary>
public class Location
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string Name { get; set; }

    public string? State { get; set; }

    public string? Municipality { get; set; }

    public string? Address { get; set; }

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    /// <summary>Identifier of the place in the route provider.</summary>
    public string? PlaceId { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}