using System.Text;

using Combustible.Api.Modules.VehicleReference.CatalogImport;

namespace Combustible.Api.Tests.Modules.VehicleReference.CatalogImport;

public class ConueeCsvReaderTests
{
    private const string Header =
        "marca,modelo,rendimiento_km_l_ciudad,rendimiento_km_l_carretera,rendimiento_km_l_combinado,emisiones_co2_g_km_ciudad,emisiones_co2_g_km_carretera,emisiones_co2_g_km_combinado,tipo_combustible,numero_cilindros,desplazamiento_cm3,tipo_transmision,relacion_compresion,potencia_maxima_hp_rpm,torque_maximo_n_m_rpm";

    private const string FileName = "catalogo_rendimientos_2026.csv";

    private static ParsedCatalog Read(string name, string content) =>
        ConueeCsvReader.Read(name, Encoding.UTF8.GetBytes(content));

    private static string Row(string brand, string model, string combined, string fuel) =>
        $"{brand},{model},10,12,{combined},1,1,1,{fuel},4L,1500,Cvt,10:1,100@6000,100@2000";

    private static ParsedCatalog ReadLines(params string[] rows) =>
        Read(FileName, string.Join("\n", [Header, .. rows]));

    [Fact]
    public void Read_RealFile_KeepsRowInvariantAndClassifiesEveryRow()
    {
        var bytes = File.ReadAllBytes(Path.Combine("Fixtures", "Conuee", FileName));

        var catalog = ConueeCsvReader.Read(FileName, bytes);

        var valid = catalog.Rows.Count(r => r.Classification == RowClassification.Valid);
        var notApplicable = catalog.Rows.Count(r => r.Classification == RowClassification.NotApplicable);
        var discarded = catalog.Rows.Count(r => r.Classification == RowClassification.Discarded);
        Assert.Equal(2026, catalog.Year);
        Assert.Equal(514, catalog.Rows.Count);
        Assert.Equal(catalog.Rows.Count, valid + notApplicable + discarded);
        Assert.True(notApplicable >= 50);
        Assert.Contains(catalog.Rows, r => r.Reason == ConueeCsvReader.ElectricReason);
        Assert.True(discarded >= 37);
        Assert.All(
            catalog.Rows.Where(r => r.Classification == RowClassification.Valid),
            r => Assert.True(r.CombinedKmPerLiter > 0));
    }

    [Fact]
    public void Read_EmptyFile_Throws()
    {
        Assert.Throws<InvalidCatalogFileException>(() => Read(FileName, string.Empty));
    }

    [Fact]
    public void Read_MissingRequiredColumn_Throws()
    {
        var ex = Assert.Throws<InvalidCatalogFileException>(() => Read(FileName, "marca,modelo\nA,B"));

        Assert.Contains("rendimiento_km_l_combinado", ex.Message);
    }

    [Theory]
    [InlineData("catalogo.csv")]
    [InlineData("catalogo_rendimientos_26.csv")]
    [InlineData("catalogo_rendimientos_2026.txt")]
    public void Read_InvalidFileName_Throws(string name)
    {
        Assert.Throws<InvalidCatalogFileException>(() => Read(name, Header));
    }

    [Fact]
    public void Read_DuplicateBrandAndModel_DiscardsAllAfterTheFirstIgnoringCase()
    {
        var catalog = ReadLines(
            Row("Acura", "ADX", "16.0", "Gasolina"),
            Row("ACURA", " adx ", "15.0", "Gasolina"),
            Row("Acura", "ADX", "16.0", "Gasolina"));

        Assert.Equal(
            [RowClassification.Valid, RowClassification.Discarded, RowClassification.Discarded],
            catalog.Rows.Select(r => r.Classification));
        Assert.All(catalog.Rows.Skip(1), r => Assert.Equal(ConueeCsvReader.DuplicateReason, r.Reason));
    }

    [Fact]
    public void Read_MissingBrandOrModel_IsDiscardedAsInvalidRecord()
    {
        var catalog = ReadLines(Row("", "ADX", "16.0", "Gasolina"), Row("Acura", " ", "16.0", "Gasolina"));

        Assert.All(catalog.Rows, r =>
        {
            Assert.Equal(RowClassification.Discarded, r.Classification);
            Assert.Equal(ConueeCsvReader.InvalidRecordReason, r.Reason);
        });
    }

    [Theory]
    [InlineData("Eléctrico", "0", ConueeCsvReader.ElectricReason)]
    [InlineData("Eléctrico", "5.5", ConueeCsvReader.ElectricReason)]
    [InlineData("Gasolina", "", ConueeCsvReader.NoYieldReason)]
    [InlineData("Gasolina", "0", ConueeCsvReader.NoYieldReason)]
    [InlineData("Diesel", "n/a", ConueeCsvReader.NoYieldReason)]
    public void Read_ElectricOrWithoutYield_IsNotApplicable(string fuel, string combined, string reason)
    {
        var catalog = ReadLines(Row("Tesla", "Model 3", combined, fuel));

        var row = Assert.Single(catalog.Rows);
        Assert.Equal(RowClassification.NotApplicable, row.Classification);
        Assert.Equal(reason, row.Reason);
    }

    [Fact]
    public void Read_ValidRow_ParsesYieldWithInvariantCultureAndKeepsFuelTextVerbatim()
    {
        var catalog = ReadLines(Row("Toyota", "RAV4", "16.25", "Gasolina / E-Rev"));

        var row = Assert.Single(catalog.Rows);
        Assert.Equal(RowClassification.Valid, row.Classification);
        Assert.Equal(16.25m, row.CombinedKmPerLiter);
        Assert.Equal("Gasolina / E-Rev", row.FuelTypeText);
    }

    [Fact]
    public void Read_NonUtf8File_IsRejectedWithEncodingMessage()
    {
        var latin1 = Encoding.Latin1.GetBytes(Header + "\n" + Row("Toyota", "Prius", "20.0", "Híbrido"));

        var ex = Assert.Throws<InvalidCatalogFileException>(() => ConueeCsvReader.Read(FileName, latin1));

        Assert.Contains("no está en UTF-8", ex.Message);
    }

    [Fact]
    public void Read_Utf8BomFile_IsAccepted()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(Header + "\n" + Row("A", "B", "10", "Gasolina"))).ToArray();

        var catalog = ConueeCsvReader.Read(FileName, bytes);

        Assert.Single(catalog.Rows);
    }

    [Fact]
    public void Read_RowWithWrongColumnCount_IsDiscarded()
    {
        var catalog = ReadLines("Acura,ADX,1,2,16.0", Row("Acura", "RDX", "15.0", "Gasolina"));

        Assert.Equal(RowClassification.Discarded, catalog.Rows[0].Classification);
        Assert.Equal($"{ConueeCsvReader.InvalidRecordReason}: 5 columnas, se esperaban 15", catalog.Rows[0].Reason);
        Assert.Equal(RowClassification.Valid, catalog.Rows[1].Classification);
    }

    [Fact]
    public void Read_UnterminatedQuote_IsRejectedAsCorrupt()
    {
        var content = Header + "\n" + "\"Acura,ADX,1,2,16.0";

        var ex = Assert.Throws<InvalidCatalogFileException>(() => Read(FileName, content));

        Assert.Contains("comillas sin cerrar", ex.Message);
    }

    [Fact]
    public void Read_QuotedFieldsWithCommasAndCrLf_AreParsed()
    {
        var content = Header + "\r\n" + Row("\"Ford, Inc\"", "\"F-150 \"\"XL\"\"\"", "9.0", "Gasolina") + "\r\n";

        var catalog = Read(FileName, content);

        var row = Assert.Single(catalog.Rows);
        Assert.Equal("Ford, Inc", row.Brand);
        Assert.Equal("F-150 \"XL\"", row.Model);
        Assert.Equal(2, row.RowNumber);
    }
}