using System.Text;

using Combustible.Api.Modules.StationsAndPrices.PriceImport;

namespace Combustible.Api.Tests.Modules.StationsAndPrices.PriceImport;

public class CneXmlReaderTests
{
    private static readonly HashSet<string> FuelCodes = ["regular", "premium", "diesel"];

    private static byte[] Xml(string places) =>
        Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<places>\n{places}\n</places>");

    private static string Place(string id, string name = "ESTACION", string x = "-99.7", string y = "20.3") =>
        $"<place place_id=\"{id}\"><name>{name}</name><cre_id>PL/{id}</cre_id><location><x>{x}</x><y>{y}</y></location></place>";

    [Fact]
    public void ReadPlaces_ValidFile_MapsLongitudeFromXAndLatitudeFromY()
    {
        var result = CneXmlReader.ReadPlaces(Xml(Place("2039", "ESTACION HIPODROMO", "-116.9214", "32.47641")));

        var station = Assert.Single(result.Rows);
        Assert.Equal(new CneStationRow("2039", "PL/2039", "ESTACION HIPODROMO", 32.47641m, -116.9214m), station);
        Assert.Empty(result.Discarded);
    }

    [Theory]
    [InlineData("", "ESTACION", "-99", "20", "place_id vacío")]
    [InlineData("2", "", "-99", "20", "Nombre vacío")]
    [InlineData("1", "ESTACION", "-99", "20", "place_id duplicado")]
    public void ReadPlaces_BadRecord_IsDiscardedAndTheRestIsKept(string id, string name, string x, string y, string reason)
    {
        var result = CneXmlReader.ReadPlaces(Xml($"{Place("1")}\n{Place(id, name, x, y)}"));

        Assert.Equal("1", Assert.Single(result.Rows).PlaceId);
        var discarded = Assert.Single(result.Discarded);
        Assert.Equal(reason, discarded.Reason);
        Assert.True(discarded.RowNumber > 0);
    }

    [Theory]
    [InlineData("abc", "20")]
    [InlineData("0", "0")]
    [InlineData("-99", "120")]
    public void ReadPlaces_InvalidCoordinates_KeepsTheStationWithoutThem(string x, string y)
    {
        var result = CneXmlReader.ReadPlaces(Xml(Place("1", "ESTACION", x, y)));

        var station = Assert.Single(result.Rows);
        Assert.Null(station.Latitude);
        Assert.Null(station.Longitude);
        Assert.Empty(result.Discarded);
    }

    [Theory]
    [InlineData("lpg", "20.5", "Tipo de combustible desconocido")]
    [InlineData("premium", "abc", "Precio no numérico")]
    [InlineData("premium", "0.01", "Precio fuera de rango")]
    [InlineData("premium", "1.00", "Precio fuera de rango")]
    [InlineData("regular", "22.95", "Combustible repetido en la estación")]
    public void ReadPrices_BadPrice_IsDiscardedAndTheRestIsKept(string type, string price, string reason)
    {
        var xml = Xml($"""<place place_id="1"><gas_price type="regular">22.95</gas_price><gas_price type="{type}">{price}</gas_price></place>""");

        var result = CneXmlReader.ReadPrices(xml, FuelCodes);

        Assert.Equal(22.95m, Assert.Single(result.Rows).Price);
        Assert.Equal(reason, Assert.Single(result.Discarded).Reason);
    }

    [Fact]
    public void ReadPrices_SameFuelWithDifferentPrices_DiscardsAllOfThem()
    {
        var xml = Xml("""<place place_id="1"><gas_price type="diesel">27</gas_price><gas_price type="regular">22.95</gas_price><gas_price type="diesel">25.35</gas_price></place>""");

        var result = CneXmlReader.ReadPrices(xml, FuelCodes);

        Assert.Equal("regular", Assert.Single(result.Rows).FuelCode);
        Assert.Equal(2, result.Discarded.Count);
        Assert.All(result.Discarded, d => Assert.Equal("Precios distintos para el mismo combustible", d.Reason));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Page not found</body></html>")]
    [InlineData("<places><place place_id=\"1\"><name>A</na")]
    [InlineData("<places></places>")]
    public void Read_BrokenFile_IsRejected(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);

        Assert.Throws<InvalidCneFileException>(() => CneXmlReader.ReadPlaces(bytes));
        Assert.Throws<InvalidCneFileException>(() => CneXmlReader.ReadPrices(bytes, FuelCodes));
    }

    [Fact]
    public void ReadPlaces_FileWithByteOrderMark_IsRead()
    {
        byte[] content = [.. Encoding.UTF8.GetPreamble(), .. Xml(Place("1"))];

        Assert.Single(CneXmlReader.ReadPlaces(content).Rows);
    }
}