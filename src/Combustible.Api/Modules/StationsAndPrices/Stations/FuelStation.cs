namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public enum FuelStationOrigin
{
    Cne,
    Manual,
}

public class FuelStation
{
    public const int PlaceIdMaxLength = 20;
    public const int CreIdMaxLength = 50;
    public const int NameMaxLength = 300;

    public Guid Id { get; init; }

    /// <summary>CNE <c>place_id</c>; null for manually registered stations.</summary>
    public string? PlaceId { get; init; }

    /// <summary>CNE <c>cre_id</c> (permit number).</summary>
    public string? CreId { get; set; }

    public required string Name { get; set; }

    /// <summary>Null, together with <see cref="Longitude"/>, when CNE never published valid coordinates.</summary>
    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public Guid? StateId { get; set; }

    public Guid? MunicipalityId { get; set; }

    public FuelStationOrigin Origin { get; init; }

    public Guid? LastDataSyncRunId { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}