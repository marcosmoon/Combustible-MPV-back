namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public class VehicleCatalogVersion
{
    public Guid Id { get; init; }

    public int Year { get; init; }

    public required string Sha256 { get; init; }

    public required string SourceUrl { get; init; }

    public required string FileName { get; init; }

    public DateTimeOffset ImportedAt { get; init; }

    public Guid DataSyncRunId { get; init; }

    public int TotalRows { get; init; }

    public int ImportedCount { get; init; }

    public int NotApplicableCount { get; init; }

    public int DiscardedCount { get; init; }
}