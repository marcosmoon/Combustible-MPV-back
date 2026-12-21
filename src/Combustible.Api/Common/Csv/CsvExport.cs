using System.Globalization;
using System.Text;

using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Time;

using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Common.Csv;

/// <summary>
/// Builds the CSV files of the exports: UTF-8 with BOM (Excel opens the accents), comma separated, Spanish headers,
/// <c>dd/MM/yyyy</c> dates and numbers with a point and no thousands separator.
/// </summary>
public static class CsvExport
{
    public const int PageSize = 100;
    public const int MaxRows = 10_000;

    public const string ContentType = "text/csv; charset=utf-8";

    public static FileContentResult ToFile(string fileName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows)
    {
        var text = new StringBuilder();
        text.Append(string.Join(',', headers.Select(h => Escape(h)))).Append("\r\n");
        foreach (var row in rows)
        {
            text.Append(string.Join(',', row.Select(cell => Escape(Format(cell))))).Append("\r\n");
        }

        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(text.ToString()))
            .ToArray();
        return new FileContentResult(bytes, ContentType) { FileDownloadName = fileName };
    }

    /// <summary>Reads every page of a list up to <see cref="MaxRows"/>, with the filters the caller already applied.</summary>
    public static async Task<IReadOnlyList<T>> AllPagesAsync<T>(Func<int, int, Task<PagedResponse<T>>> fetch)
    {
        var all = new List<T>();
        for (var page = 1; all.Count < MaxRows; page++)
        {
            var current = await fetch(page, PageSize);
            all.AddRange(current.Items);
            if (current.Items.Count < PageSize || all.Count >= current.Total)
            {
                break;
            }
        }

        return all;
    }

    public static string Format(object? cell) => cell switch
    {
        null => string.Empty,
        string text => Neutralize(text),
        bool yes => yes ? "Sí" : "No",
        DateOnly date => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm", CultureInfo.InvariantCulture),
        DateTimeOffset instant => MexicoTime.ToLocal(instant).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => Neutralize(cell.ToString() ?? string.Empty),
    };

    /// <summary>A text that starts like a formula would run in Excel; the apostrophe makes it plain text.</summary>
    private static string Neutralize(string text) =>
        text.Length > 0 && "=+-@\t\r".Contains(text[0]) ? "'" + text : text;

    private static string Escape(string text) =>
        text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
}