namespace Combustible.Api.Modules.StationsAndPrices.PriceImport;

/// <summary>The two CNE publications of one run.</summary>
public record CneFiles(byte[] Places, byte[] Prices)
{
    public const string PlacesFileName = "places.xml";
    public const string PricesFileName = "prices.xml";
}

public record CneStationRow(string PlaceId, string? CreId, string Name, decimal? Latitude, decimal? Longitude);

public record CnePriceRow(int RowNumber, string PlaceId, string FuelCode, decimal Price);

public record CneDiscardedRow(string FileName, int RowNumber, string Reason, string? RawLine);

public record CneParsedFile<T>(IReadOnlyList<T> Rows, IReadOnlyList<CneDiscardedRow> Discarded);

public record CneImportResult(
    int StationRows,
    int PriceRows,
    int StationsAdded,
    int StationsUpdated,
    int PricesAdded,
    int StationsLocated,
    IReadOnlyList<CneDiscardedRow> Discarded);

public class InvalidCneFileException(string message) : Exception(message);