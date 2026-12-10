namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>A company vehicle created from a catalog model; tank and performance may differ from it.</summary>
public class Vehicle
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string Plate { get; init; }

    public Guid VehicleModelId { get; init; }

    public Guid FuelTypeId { get; init; }

    public decimal TankLiters { get; set; }

    public bool TankLitersAdjusted { get; set; }

    public decimal CombinedKmPerLiter { get; set; }

    public bool CombinedKmPerLiterAdjusted { get; set; }

    /// <summary>Km the vehicle drives per day; <c>null</c> means the company default is used.</summary>
    public decimal? KmPerDay { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}