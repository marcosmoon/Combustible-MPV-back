namespace Combustible.Api.Modules.StationsAndPrices.Stations;

/// <summary>A price a station started charging. Rows are only appended, never updated or deleted.</summary>
public class FuelPrice
{
    public Guid Id { get; init; }

    public Guid FuelStationId { get; init; }

    public Guid FuelTypeId { get; init; }

    public decimal Price { get; init; }

    public DateTimeOffset EffectiveAt { get; init; }

    public Guid? DataSyncRunId { get; init; }
}