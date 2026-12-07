using System.Security.Cryptography;

using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public record DiscardedRow(string FileName, int RowNumber, string Reason, string? RawLine);

public record ConueeImportResult(
    int VersionsCreated,
    int TotalRows,
    int ImportedCount,
    int NotApplicableCount,
    int DiscardedCount,
    IReadOnlyList<DiscardedRow> DiscardedRows);

/// <summary>
/// Stages the CONUEE catalog on the shared <see cref="AppDbContext"/>. It never saves or opens a transaction:
/// the caller owns both.
/// </summary>
public class ConueeCatalogImporter(AppDbContext db, TimeProvider timeProvider)
{
    private const int RawLineMaxLength = 1000;

    /// <exception cref="InvalidCatalogFileException">A file is invalid; nothing was staged.</exception>
    public async Task<ConueeImportResult> StageAsync(
        IReadOnlyList<ConueeFile> files,
        Guid dataSyncRunId,
        CancellationToken cancellationToken)
    {
        var parsed = files
            .Select(f => (File: f, Sha256: Convert.ToHexStringLower(SHA256.HashData(f.Content)), Catalog: ConueeCsvReader.Read(f.FileName, f.Content)))
            .ToList();

        var total = new Counts();
        var discarded = new List<DiscardedRow>();
        foreach (var (file, sha256, catalog) in parsed)
        {
            var alreadyImported = await db.Set<VehicleCatalogVersion>()
                .AnyAsync(v => v.Year == catalog.Year && v.Sha256 == sha256, cancellationToken);
            if (!alreadyImported)
            {
                total.Add(Stage(dataSyncRunId, file, sha256, catalog, discarded));
            }
        }

        return new ConueeImportResult(total.Versions, total.Rows, total.Imported, total.NotApplicable, total.Discarded, discarded);
    }

    private Counts Stage(Guid runId, ConueeFile file, string sha256, ParsedCatalog catalog, List<DiscardedRow> discarded)
    {
        var versionId = Guid.NewGuid();
        var counts = new Counts { Versions = 1, Rows = catalog.Rows.Count };

        foreach (var row in catalog.Rows)
        {
            if (row.Classification == RowClassification.Discarded)
            {
                counts.Discarded++;
                discarded.Add(new DiscardedRow(catalog.FileName, row.RowNumber, row.Reason!, Truncate(row.RawLine)));
                continue;
            }

            var applicable = row.Classification == RowClassification.Valid;
            if (applicable)
            {
                counts.Imported++;
            }
            else
            {
                counts.NotApplicable++;
            }

            db.Add(new VehicleReferenceData
            {
                Id = Guid.NewGuid(),
                VehicleCatalogVersionId = versionId,
                Year = catalog.Year,
                Brand = row.Brand,
                Model = row.Model,
                FuelTypeText = row.FuelTypeText,
                CombinedKmPerLiter = row.CombinedKmPerLiter,
                IsApplicable = applicable,
                NotApplicableReason = applicable ? null : row.Reason,
            });
        }

        db.Add(new VehicleCatalogVersion
        {
            Id = versionId,
            Year = catalog.Year,
            Sha256 = sha256,
            SourceUrl = file.SourceUrl,
            FileName = file.FileName,
            ImportedAt = timeProvider.GetUtcNow(),
            DataSyncRunId = runId,
            TotalRows = counts.Rows,
            ImportedCount = counts.Imported,
            NotApplicableCount = counts.NotApplicable,
            DiscardedCount = counts.Discarded,
        });
        return counts;
    }

    private static string Truncate(string raw) =>
        raw.Length > RawLineMaxLength ? raw[..RawLineMaxLength] : raw;

    private sealed class Counts
    {
        public int Versions { get; set; }

        public int Rows { get; set; }

        public int Imported { get; set; }

        public int NotApplicable { get; set; }

        public int Discarded { get; set; }

        public void Add(Counts other)
        {
            Versions += other.Versions;
            Rows += other.Rows;
            Imported += other.Imported;
            NotApplicable += other.NotApplicable;
            Discarded += other.Discarded;
        }
    }
}