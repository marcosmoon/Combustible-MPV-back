namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public class VehicleReferenceData
{
    public Guid Id { get; init; }

    public Guid VehicleCatalogVersionId { get; init; }

    public int Year { get; init; }

    public required string Brand { get; init; }

    public required string Model { get; init; }

    /// <summary>Source column tipo_combustible, verbatim.</summary>
    public required string FuelTypeText { get; init; }

    public decimal? CombinedKmPerLiter { get; init; }

    public bool IsApplicable { get; init; }

    public string? NotApplicableReason { get; init; }
}