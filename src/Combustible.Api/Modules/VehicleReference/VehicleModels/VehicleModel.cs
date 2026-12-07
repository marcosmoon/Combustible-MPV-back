using Combustible.Api.Modules.VehicleReference.FuelTypes;

namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

public enum VehicleModelOrigin
{
    Conuee,
    Manual,
}

public class VehicleModel
{
    public Guid Id { get; init; }

    public required string Brand { get; set; }

    public required string Model { get; set; }

    public int Year { get; set; }

    public Guid FuelTypeId { get; set; }

    public decimal CombinedKmPerLiter { get; set; }

    public decimal TankLiters { get; set; }

    public VehicleModelOrigin Origin { get; init; }

    /// <summary>The CONUEE catalog row this model was created from; required when <see cref="Origin"/> is Conuee.</summary>
    public Guid? VehicleReferenceDataId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}