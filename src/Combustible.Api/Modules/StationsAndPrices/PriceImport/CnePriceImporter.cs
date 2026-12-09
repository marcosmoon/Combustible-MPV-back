using System.Data;

using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.PriceImport;

/// <summary>
/// Applies the CNE publications to stations and price history. The caller owns the transaction,
/// which must already be open on the shared <see cref="AppDbContext"/>; the set-based work lives in
/// the <c>dbo.usp_*</c> stored procedures of the database.
/// </summary>
public class CnePriceImporter(AppDbContext db, TimeProvider timeProvider, ReferencePriceCalculator referencePrices)
{
    public const string AuditUser = "sync:cne";
    public const string OrphanPriceReason = "Precio sin estación";

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(300);

    /// <exception cref="InvalidCneFileException">A file is invalid; nothing was written.</exception>
    public async Task<CneImportResult> ApplyAsync(CneFiles files, Guid dataSyncRunId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The CNE import requires an open transaction.");
        }

        db.Database.SetCommandTimeout(CommandTimeout);

        var fuelTypes = await db.Set<FuelType>().AsNoTracking()
            .ToDictionaryAsync(f => f.CneCode, f => f.Id, cancellationToken);

        // Both files are parsed before the first write.
        var places = CneXmlReader.ReadPlaces(files.Places);
        var prices = CneXmlReader.ReadPrices(files.Prices, fuelTypes.Keys.ToHashSet());

        var now = timeProvider.GetUtcNow();
        var stations = ToTable(places.Rows);
        var priceRows = ToTable(prices.Rows, fuelTypes);

        var applied = (await db.Database.SqlQuery<CneStationsApplied>(
            $"""
            EXEC dbo.usp_ApplyCneStations
                @Stations = {StationsParameter(stations)},
                @RunId = {dataSyncRunId},
                @Now = {now},
                @User = {AuditUser},
                @Origin = {nameof(FuelStationOrigin.Cne)}
            """).ToListAsync(cancellationToken)).Single();

        // Read after the stations are applied, so a station added by this same file is not an orphan.
        var knownPlaceIds = (await db.Set<FuelStation>()
            .Where(s => s.PlaceId != null)
            .Select(s => s.PlaceId!)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orphans = prices.Rows
            .Where(p => !knownPlaceIds.Contains(p.PlaceId))
            .OrderBy(p => p.RowNumber);

        var pricesApplied = (await db.Database.SqlQuery<CnePricesApplied>(
            $"EXEC dbo.usp_ApplyCnePrices @Prices = {PricesParameter(priceRows)}, @RunId = {dataSyncRunId}, @Now = {now}")
            .ToListAsync(cancellationToken)).Single();

        var located = (await db.Database.SqlQuery<CneStationsLocated>(
            $"EXEC dbo.usp_LocateCneStations @Stations = {StationsParameter(stations)}")
            .ToListAsync(cancellationToken)).Single();

        await referencePrices.RecalculateAsync(now, cancellationToken);

        return new CneImportResult(
            places.Rows.Count,
            prices.Rows.Count,
            applied.Added,
            applied.Updated,
            pricesApplied.Added,
            located.Located + located.Cleared,
            [
                .. places.Discarded,
                .. prices.Discarded,
                .. orphans.Select(o => new CneDiscardedRow(CneFiles.PricesFileName, o.RowNumber, OrphanPriceReason, $"place_id={o.PlaceId}")),
            ]);
    }

    private static SqlParameter StationsParameter(DataTable stations) =>
        new("@Stations", SqlDbType.Structured)
        {
            TypeName = "dbo.CneStationImport",
            Value = stations,
        };

    private static SqlParameter PricesParameter(DataTable prices) =>
        new("@Prices", SqlDbType.Structured)
        {
            TypeName = "dbo.CnePriceImport",
            Value = prices,
        };

    private static DataTable ToTable(IReadOnlyList<CneStationRow> stations)
    {
        var table = new DataTable();
        table.Columns.Add("PlaceId", typeof(string));
        table.Columns.Add("CreId", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Latitude", typeof(decimal));
        table.Columns.Add("Longitude", typeof(decimal));
        foreach (var station in stations)
        {
            table.Rows.Add(station.PlaceId, (object?)station.CreId ?? DBNull.Value, station.Name, (object?)station.Latitude ?? DBNull.Value, (object?)station.Longitude ?? DBNull.Value);
        }

        return table;
    }

    private static DataTable ToTable(IReadOnlyList<CnePriceRow> prices, IReadOnlyDictionary<string, Guid> fuelTypes)
    {
        var table = new DataTable();
        table.Columns.Add("RowNumber", typeof(int));
        table.Columns.Add("PlaceId", typeof(string));
        table.Columns.Add("FuelTypeId", typeof(Guid));
        table.Columns.Add("Price", typeof(decimal));
        foreach (var price in prices)
        {
            table.Rows.Add(price.RowNumber, price.PlaceId, fuelTypes[price.FuelCode], price.Price);
        }

        return table;
    }

    public sealed class CneStationsApplied
    {
        public int Added { get; set; }

        public int Updated { get; set; }
    }

    public sealed class CnePricesApplied
    {
        public int Added { get; set; }
    }

    public sealed class CneStationsLocated
    {
        public int Located { get; set; }

        public int Cleared { get; set; }
    }
}