namespace Combustible.Api.Modules.VehicleReference.CatalogQuery;

public record CatalogVersionResponse(
    Guid Id,
    int Year,
    string FileName,
    string SourceUrl,
    DateTimeOffset ImportedAt,
    bool IsLatestForYear,
    int TotalRows,
    int ImportedCount,
    int NotApplicableCount,
    int DiscardedCount);

public record CatalogItemResponse(
    Guid Id,
    string Brand,
    string Model,
    int Year,
    string FuelTypeText,
    decimal? CombinedKmPerLiter,
    bool IsApplicable,
    string? NotApplicableReason,
    Guid VersionId,
    string VersionFileName,
    DateTimeOffset VersionImportedAt,
    string VersionSourceUrl,
    IReadOnlyList<Guid> AllowedFuelTypeIds);