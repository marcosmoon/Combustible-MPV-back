using System.Text;

using Combustible.Api.Common.Csv;

namespace Combustible.Api.Tests.Common;

public class CsvExportTests
{
    private static string Text(Microsoft.AspNetCore.Mvc.FileContentResult file) => Encoding.UTF8.GetString(file.FileContents).TrimStart('\uFEFF');

    [Fact]
    public void ToFile_WritesBomHeadersAndEscapesCommasQuotesAndNewlines()
    {
        var file = CsvExport.ToFile("a.csv", ["Nombre", "Nota"], [["Pérez, Ana", "dijo \"hola\"\nadiós"]]);

        Assert.Equal([0xEF, 0xBB, 0xBF], file.FileContents.Take(3).ToArray());
        Assert.Equal("Nombre,Nota\r\n\"Pérez, Ana\",\"dijo \"\"hola\"\"\nadiós\"\r\n", Text(file));
        Assert.Equal("a.csv", file.FileDownloadName);
    }

    [Fact]
    public void Format_UsesMexicanDatesAndInvariantNumbers()
    {
        Assert.Equal("31/10/2026", CsvExport.Format(new DateOnly(2026, 10, 31)));
        Assert.Equal("09:05", CsvExport.Format(new TimeOnly(9, 5)));
        Assert.Equal("1234.5", CsvExport.Format(1234.5m));
        Assert.Equal("-3.2", CsvExport.Format(-3.2m));
        Assert.Equal("Sí", CsvExport.Format(true));
        Assert.Equal(string.Empty, CsvExport.Format(null));
    }

    [Theory]
    [InlineData("=SUMA(A1)", "'=SUMA(A1)")]
    [InlineData("+52 55", "'+52 55")]
    [InlineData("@usuario", "'@usuario")]
    [InlineData("Normal", "Normal")]
    public void Format_NeutralizesTextThatExcelWouldRunAsAFormula(string input, string expected) =>
        Assert.Equal(expected, CsvExport.Format(input));

    [Fact]
    public async Task AllPagesAsync_ReadsEveryPageAndStopsAtTheTotal()
    {
        var calls = 0;
        var all = await CsvExport.AllPagesAsync((page, size) =>
        {
            calls++;
            var items = Enumerable.Range((page - 1) * size, page == 3 ? 5 : size).ToList();
            return Task.FromResult(new Combustible.Api.Common.Paging.PagedResponse<int>(items, page, size, 205));
        });

        Assert.Equal(205, all.Count);
        Assert.Equal(3, calls);
    }
}