namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices;

public enum ReferencePriceOrigin
{
    CneCalculated,
}

/// <summary>
/// The median price of a zone (state) and fuel on a cutoff date, calculated from the CNE prices of
/// the stations located in that zone. Rows are replaced only for the cutoff date of each import.
/// </summary>
public class ReferencePrice
{
    public Guid Id { get; init; }

    public Guid StateId { get; init; }

    public Guid FuelTypeId { get; init; }

    public DateOnly CutoffDate { get; init; }

    public decimal Price { get; init; }

    public int StationCount { get; init; }

    public ReferencePriceOrigin Origin { get; init; }
}