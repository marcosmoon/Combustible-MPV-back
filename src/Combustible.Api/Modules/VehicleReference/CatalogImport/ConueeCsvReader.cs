using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public enum RowClassification
{
    Valid,
    NotApplicable,
    Discarded,
}

public record ParsedRow(
    int RowNumber,
    string RawLine,
    RowClassification Classification,
    string? Reason,
    string Brand,
    string Model,
    string FuelTypeText,
    decimal? CombinedKmPerLiter);

public record ParsedCatalog(string FileName, int Year, IReadOnlyList<ParsedRow> Rows);

public class InvalidCatalogFileException(string message) : Exception(message);

/// <summary>Pure parser for the CONUEE fuel-yield CSV. Does not touch the database.</summary>
public static partial class ConueeCsvReader
{
    public const string InvalidRecordReason = "Registro inválido";
    public const string DuplicateReason = "Duplicado";
    public const string ElectricReason = "Eléctrico";
    public const string NoYieldReason = "Sin rendimiento";

    private static readonly string[] RequiredColumns =
        ["marca", "modelo", "rendimiento_km_l_combinado", "tipo_combustible"];

    [GeneratedRegex(@"^catalogo_rendimientos_(\d{4})\.csv$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNamePattern();

    public static bool IsValidFileName(string fileName) => FileNamePattern().IsMatch(fileName);

    public static ParsedCatalog Read(string fileName, byte[] content)
    {
        var match = FileNamePattern().Match(fileName);
        if (!match.Success)
        {
            throw new InvalidCatalogFileException(
                $"El nombre de archivo '{fileName}' no tiene el formato catalogo_rendimientos_AAAA.csv.");
        }

        var year = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var records = SplitRecords(fileName, DecodeUtf8(fileName, content));
        if (records.Count == 0)
        {
            throw new InvalidCatalogFileException($"El archivo '{fileName}' está vacío.");
        }

        var header = records[0].Fields.Select(h => h.Trim().ToLowerInvariant()).ToList();
        var missing = RequiredColumns.Where(c => !header.Contains(c)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidCatalogFileException(
                $"Al archivo '{fileName}' le faltan columnas: {string.Join(", ", missing)}.");
        }

        var rows = Classify(records.Skip(1), header);
        return new ParsedCatalog(fileName, year, rows);
    }

    private static List<ParsedRow> Classify(IEnumerable<CsvRecord> records, List<string> header)
    {
        var brandIndex = header.IndexOf("marca");
        var modelIndex = header.IndexOf("modelo");
        var yieldIndex = header.IndexOf("rendimiento_km_l_combinado");
        var fuelIndex = header.IndexOf("tipo_combustible");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<ParsedRow>();
        foreach (var record in records)
        {
            var brand = Field(record, brandIndex);
            var model = Field(record, modelIndex);
            var fuel = Field(record, fuelIndex);
            var yieldText = Field(record, yieldIndex);

            ParsedRow Row(RowClassification classification, string? reason, decimal? km = null) =>
                new(record.RowNumber, record.Raw, classification, reason, brand, model, fuel, km);

            if (record.Fields.Count != header.Count)
            {
                rows.Add(Row(
                    RowClassification.Discarded,
                    $"{InvalidRecordReason}: {record.Fields.Count} columnas, se esperaban {header.Count}"));
            }
            else if (brand.Length == 0 || model.Length == 0)
            {
                rows.Add(Row(RowClassification.Discarded, InvalidRecordReason));
            }
            else if (!seen.Add($"{brand}\u0001{model}"))
            {
                rows.Add(Row(RowClassification.Discarded, DuplicateReason));
            }
            else if (IsElectric(fuel))
            {
                rows.Add(Row(RowClassification.NotApplicable, ElectricReason));
            }
            else if (TryParsePositive(yieldText, out var kmPerLiter))
            {
                rows.Add(Row(RowClassification.Valid, null, kmPerLiter));
            }
            else
            {
                rows.Add(Row(RowClassification.NotApplicable, NoYieldReason));
            }
        }

        return rows;
    }

    private static bool IsElectric(string fuel) =>
        fuel.StartsWith("Eléctrico", StringComparison.OrdinalIgnoreCase)
        || fuel.StartsWith("Electrico", StringComparison.OrdinalIgnoreCase);

    private static bool TryParsePositive(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value > 0;

    private static string Field(CsvRecord record, int index) =>
        index < record.Fields.Count ? record.Fields[index].Trim() : string.Empty;

    private static string DecodeUtf8(string fileName, byte[] content)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(content)
                .TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidCatalogFileException(
                $"El archivo '{fileName}' no está en UTF-8. Descárgalo de nuevo sin abrirlo en Excel.");
        }
    }

    private record CsvRecord(int RowNumber, List<string> Fields, string Raw);

    /// <summary>RFC 4180 splitter: quoted fields, escaped quotes and CRLF or LF line ends. Blank lines are skipped.</summary>
    private static List<CsvRecord> SplitRecords(string fileName, string text)
    {
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var recordStart = 0;
        var recordNumber = 0;

        void EndRecord(int end)
        {
            recordNumber++;
            fields.Add(field.ToString());
            var raw = text[recordStart..end];
            var isBlank = fields.Count == 1 && fields[0].Length == 0;
            if (!isBlank)
            {
                records.Add(new CsvRecord(recordNumber, fields, raw));
            }

            fields = [];
            field.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n' || c == '\r')
            {
                EndRecord(i);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                recordStart = i + 1;
            }
            else
            {
                field.Append(c);
            }
        }

        if (inQuotes)
        {
            throw new InvalidCatalogFileException($"El archivo '{fileName}' está corrupto (comillas sin cerrar).");
        }

        if (recordStart < text.Length)
        {
            EndRecord(text.Length);
        }

        return records;
    }
}