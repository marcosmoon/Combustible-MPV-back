using System.Globalization;
using System.Xml;
using System.Xml.Linq;

using Combustible.Api.Modules.StationsAndPrices.Stations;

namespace Combustible.Api.Modules.StationsAndPrices.PriceImport;

/// <summary>
/// Reads the CNE <c>places</c> and <c>prices</c> XML. A broken file is rejected as a whole; a bad record is
/// reported and skipped.
/// </summary>
public static class CneXmlReader
{
    // CNE publishes 0.01 or 1.00 when a station did not report a price.
    public const decimal MinPrice = 10m;
    public const decimal MaxPrice = 60m;

    private const int RawLineMaxLength = 1000;

    public static CneParsedFile<CneStationRow> ReadPlaces(byte[] content)
    {
        var rows = new List<CneStationRow>();
        var discarded = new List<CneDiscardedRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var place in ReadPlaceElements(content, CneFiles.PlacesFileName))
        {
            var placeId = PlaceId(place);
            var name = place.Element("name")?.Value.Trim() ?? string.Empty;
            var creId = place.Element("cre_id")?.Value.Trim();
            var x = place.Element("location")?.Element("x")?.Value;
            var y = place.Element("location")?.Element("y")?.Value;
            var coordinates = ParseCoordinates(x, y);

            var reason = PlaceIdProblem(placeId)
                ?? (seen.Contains(placeId) ? "place_id duplicado" : null)
                ?? (name.Length == 0 ? "Nombre vacío" : null)
                ?? (coordinates is null ? "Coordenadas inválidas" : null);
            if (reason is not null)
            {
                discarded.Add(Discard(CneFiles.PlacesFileName, place, reason, $"place_id={placeId}; name={name}; x={x}; y={y}"));
                continue;
            }

            seen.Add(placeId);
            rows.Add(new CneStationRow(
                placeId,
                string.IsNullOrEmpty(creId) ? null : Truncate(creId, FuelStation.CreIdMaxLength),
                Truncate(name, FuelStation.NameMaxLength),
                coordinates!.Value.Latitude,
                coordinates.Value.Longitude));
        }

        return new CneParsedFile<CneStationRow>(rows, discarded);
    }

    public static CneParsedFile<CnePriceRow> ReadPrices(byte[] content, IReadOnlySet<string> knownFuelCodes)
    {
        var candidates = new List<(CnePriceRow Row, string Raw)>();
        var discarded = new List<CneDiscardedRow>();

        foreach (var place in ReadPlaceElements(content, CneFiles.PricesFileName))
        {
            var placeId = PlaceId(place);
            if (PlaceIdProblem(placeId) is { } placeProblem)
            {
                discarded.Add(Discard(CneFiles.PricesFileName, place, placeProblem, $"place_id={placeId}"));
                continue;
            }

            foreach (var gasPrice in place.Elements("gas_price"))
            {
                var fuelCode = gasPrice.Attribute("type")?.Value.Trim().ToLowerInvariant() ?? string.Empty;
                var raw = $"place_id={placeId}; type={fuelCode}; price={gasPrice.Value}";
                var isNumber = decimal.TryParse(gasPrice.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var price);

                var reason = !knownFuelCodes.Contains(fuelCode) ? "Tipo de combustible desconocido"
                    : !isNumber ? "Precio no numérico"
                    : price < MinPrice || price > MaxPrice ? "Precio fuera de rango"
                    : null;
                if (reason is not null)
                {
                    discarded.Add(Discard(CneFiles.PricesFileName, gasPrice, reason, raw));
                    continue;
                }

                candidates.Add((new CnePriceRow(LineOf(gasPrice), placeId, fuelCode, Math.Round(price, 3)), raw));
            }
        }

        // CNE sometimes repeats a fuel within a station. Different prices are all dropped: none can be trusted.
        var rows = new List<CnePriceRow>();
        foreach (var group in candidates.GroupBy(c => (c.Row.PlaceId.ToLowerInvariant(), c.Row.FuelCode)))
        {
            var conflicting = group.Select(c => c.Row.Price).Distinct().Count() > 1;
            if (!conflicting)
            {
                rows.Add(group.First().Row);
            }

            discarded.AddRange(group.Skip(conflicting ? 0 : 1).Select(c => new CneDiscardedRow(
                CneFiles.PricesFileName,
                c.Row.RowNumber,
                conflicting ? "Precios distintos para el mismo combustible" : "Combustible repetido en la estación",
                Truncate(c.Raw, RawLineMaxLength))));
        }

        return new CneParsedFile<CnePriceRow>(rows, discarded);
    }

    private static List<XElement> ReadPlaceElements(byte[] content, string fileName)
    {
        if (content.Length == 0)
        {
            throw new InvalidCneFileException($"El archivo {fileName} está vacío.");
        }

        var places = new List<XElement>();
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true });
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element || reader.Name != "places")
            {
                throw new InvalidCneFileException($"El archivo {fileName} no tiene la estructura esperada.");
            }

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Name == "place")
                {
                    using var subtree = reader.ReadSubtree();
                    places.Add(XElement.Load(subtree, LoadOptions.SetLineInfo));
                }
            }
        }
        catch (XmlException)
        {
            throw new InvalidCneFileException($"El archivo {fileName} está corrupto o incompleto.");
        }

        return places.Count > 0
            ? places
            : throw new InvalidCneFileException($"El archivo {fileName} no contiene estaciones.");
    }

    private static string PlaceId(XElement place) => place.Attribute("place_id")?.Value.Trim() ?? string.Empty;

    private static string? PlaceIdProblem(string placeId) =>
        placeId.Length == 0 ? "place_id vacío"
        : placeId.Length > FuelStation.PlaceIdMaxLength ? "place_id demasiado largo"
        : null;

    private static (decimal Latitude, decimal Longitude)? ParseCoordinates(string? x, string? y)
    {
        if (!decimal.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
            || !decimal.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
            || latitude is < -90 or > 90
            || longitude is < -180 or > 180
            || (latitude == 0 && longitude == 0))
        {
            return null;
        }

        return (Math.Round(latitude, 6), Math.Round(longitude, 6));
    }

    private static CneDiscardedRow Discard(string fileName, XElement element, string reason, string raw) =>
        new(fileName, LineOf(element), reason, Truncate(raw, RawLineMaxLength));

    private static int LineOf(XElement element) => ((IXmlLineInfo)element).LineNumber;

    private static string Truncate(string value, int maxLength) => value.Length > maxLength ? value[..maxLength] : value;
}