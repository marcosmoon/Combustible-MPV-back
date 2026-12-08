using System.Data;

using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Combustible.Api.Modules.StationsAndPrices.PriceImport;

/// <summary>
/// Applies the CNE publications to stations and price history, set-based. The caller owns the transaction,
/// which must already be open on the shared <see cref="AppDbContext"/>.
/// </summary>
public class CnePriceImporter(AppDbContext db, TimeProvider timeProvider, ReferencePriceCalculator referencePrices)
{
    public const string AuditUser = "sync:cne";
    public const string OrphanPriceReason = "Precio sin estación";

    private const int CommandTimeoutSeconds = 300;

    private const string CreateStagingSql = """
        CREATE TABLE #CneStations (
            PlaceId nvarchar(20) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
            CreId nvarchar(50) COLLATE DATABASE_DEFAULT NULL,
            Name nvarchar(300) COLLATE DATABASE_DEFAULT NOT NULL,
            Latitude decimal(9,6) NULL,
            Longitude decimal(9,6) NULL);
        CREATE TABLE #CnePrices (
            RowNumber int NOT NULL,
            PlaceId nvarchar(20) COLLATE DATABASE_DEFAULT NOT NULL,
            FuelTypeId uniqueidentifier NOT NULL,
            Price decimal(9,3) NOT NULL,
            PRIMARY KEY (PlaceId, FuelTypeId));
        """;

    private const string DropStagingSql = "DROP TABLE #CneStations; DROP TABLE #CnePrices;";

    // A station does not move: invalid coordinates in a file keep the last valid ones.
    private const string UpdateStationsSql = """
        UPDATE s
        SET s.Name = t.Name, s.CreId = t.CreId, s.Latitude = COALESCE(t.Latitude, s.Latitude), s.Longitude = COALESCE(t.Longitude, s.Longitude),
            s.UpdatedAt = @now, s.UpdatedBy = @user, s.LastDataSyncRunId = @runId
        FROM FuelStations s
        JOIN #CneStations t ON t.PlaceId = s.PlaceId
        WHERE EXISTS (SELECT s.Name, s.CreId, s.Latitude, s.Longitude EXCEPT SELECT t.Name, t.CreId, COALESCE(t.Latitude, s.Latitude), COALESCE(t.Longitude, s.Longitude))
        """;

    private const string InsertStationsSql = """
        INSERT INTO FuelStations (Id, PlaceId, CreId, Name, Latitude, Longitude, Origin, LastDataSyncRunId, CreatedAt, CreatedBy)
        SELECT NEWID(), t.PlaceId, t.CreId, t.Name, t.Latitude, t.Longitude, @origin, @runId, @now, @user
        FROM #CneStations t
        WHERE NOT EXISTS (SELECT 1 FROM FuelStations s WHERE s.PlaceId = t.PlaceId)
        """;

    private const string OrphanPricesSql = """
        SELECT p.RowNumber, p.PlaceId
        FROM #CnePrices p
        WHERE NOT EXISTS (SELECT 1 FROM FuelStations s WHERE s.PlaceId = p.PlaceId)
        ORDER BY p.RowNumber
        """;

    // Only a price that differs from the latest one of that station and fuel is appended.
    private const string InsertPricesSql = """
        INSERT INTO FuelPriceHistory (Id, FuelStationId, FuelTypeId, Price, EffectiveAt, DataSyncRunId)
        SELECT NEWID(), s.Id, p.FuelTypeId, p.Price, @now, @runId
        FROM #CnePrices p
        JOIN FuelStations s ON s.PlaceId = p.PlaceId
        OUTER APPLY (
            SELECT TOP (1) h.Price
            FROM FuelPriceHistory h
            WHERE h.FuelStationId = s.Id AND h.FuelTypeId = p.FuelTypeId
            ORDER BY h.EffectiveAt DESC) latest
        WHERE latest.Price IS NULL OR latest.Price <> p.Price
        """;

    // The state and municipality come from the INEGI polygons, never from the CNE file.
    // The spatial index is forced: left to choose, SQL Server scans every polygon and the import times out.
    private const string LocateStationsSql = """
        UPDATE s
        SET s.StateId = located.StateId, s.MunicipalityId = located.MunicipalityId
        FROM FuelStations s
        JOIN #CneStations t ON t.PlaceId = s.PlaceId
        CROSS APPLY (
            SELECT TOP (1) m.StateId, m.Id AS MunicipalityId
            FROM GeoMunicipalities m WITH (INDEX(IX_GeoMunicipalities_Polygon))
            WHERE m.Polygon.STContains(s.Point) = 1
            ORDER BY m.Id) located
        WHERE s.StateId IS NULL OR s.StateId <> located.StateId
            OR s.MunicipalityId IS NULL OR s.MunicipalityId <> located.MunicipalityId
        """;

    // Coordinates with no INEGI polygon (invalid or outside Mexico) leave the station without a zone.
    private const string ClearUnlocatableStationsSql = """
        UPDATE s
        SET s.StateId = NULL, s.MunicipalityId = NULL
        FROM FuelStations s
        JOIN #CneStations t ON t.PlaceId = s.PlaceId
        WHERE (s.StateId IS NOT NULL OR s.MunicipalityId IS NOT NULL)
            AND NOT EXISTS (
                SELECT 1 FROM GeoMunicipalities m WITH (INDEX(IX_GeoMunicipalities_Polygon))
                WHERE m.Polygon.STContains(s.Point) = 1)
        """;

    /// <exception cref="InvalidCneFileException">A file is invalid; nothing was written.</exception>
    public async Task<CneImportResult> ApplyAsync(CneFiles files, Guid dataSyncRunId, CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("The CNE import requires an open transaction.");
        var fuelTypes = await db.Set<FuelType>().AsNoTracking()
            .ToDictionaryAsync(f => f.CneCode, f => f.Id, cancellationToken);

        // Both files are parsed before the first write.
        var places = CneXmlReader.ReadPlaces(files.Places);
        var prices = CneXmlReader.ReadPrices(files.Prices, fuelTypes.Keys.ToHashSet());

        var connection = (SqlConnection)db.Database.GetDbConnection();
        var sqlTransaction = (SqlTransaction)transaction.GetDbTransaction();
        var now = timeProvider.GetUtcNow();

        // Staging statements go without parameters: a parameterized batch would drop its temp tables on exit.
        await ExecuteAsync(Command(CreateStagingSql));
        await BulkCopyAsync("#CneStations", ToTable(places.Rows));
        await BulkCopyAsync("#CnePrices", ToTable(prices.Rows, fuelTypes));

        var updated = await ExecuteAsync(AuditedCommand(UpdateStationsSql));
        var added = await ExecuteAsync(AuditedCommand(InsertStationsSql));
        var orphans = await ReadOrphansAsync();
        var pricesAdded = await ExecuteAsync(AuditedCommand(InsertPricesSql));
        var located = await ExecuteAsync(Command(LocateStationsSql));
        var cleared = await ExecuteAsync(Command(ClearUnlocatableStationsSql));
        await referencePrices.RecalculateAsync(now, cancellationToken);
        await ExecuteAsync(Command(DropStagingSql));

        return new CneImportResult(
            places.Rows.Count,
            prices.Rows.Count,
            added,
            updated,
            pricesAdded,
            located + cleared,
            [.. places.Discarded, .. prices.Discarded, .. orphans]);

        SqlCommand Command(string sql) =>
            new(sql, connection, sqlTransaction) { CommandTimeout = CommandTimeoutSeconds };

        SqlCommand AuditedCommand(string sql)
        {
            var command = Command(sql);
            command.Parameters.Add("@now", SqlDbType.DateTimeOffset).Value = now;
            command.Parameters.Add("@user", SqlDbType.NVarChar, 100).Value = AuditUser;
            command.Parameters.Add("@runId", SqlDbType.UniqueIdentifier).Value = dataSyncRunId;
            command.Parameters.Add("@origin", SqlDbType.NVarChar, 10).Value = nameof(FuelStationOrigin.Cne);
            return command;
        }

        async Task<int> ExecuteAsync(SqlCommand command)
        {
            await using (command)
            {
                return await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        async Task BulkCopyAsync(string destination, DataTable rows)
        {
            using var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, sqlTransaction)
            {
                DestinationTableName = destination,
                BulkCopyTimeout = CommandTimeoutSeconds,
            };
            foreach (DataColumn column in rows.Columns)
            {
                bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            }

            await bulkCopy.WriteToServerAsync(rows, cancellationToken);
        }

        async Task<List<CneDiscardedRow>> ReadOrphansAsync()
        {
            await using var command = Command(OrphanPricesSql);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<CneDiscardedRow>();
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new CneDiscardedRow(CneFiles.PricesFileName, reader.GetInt32(0), OrphanPriceReason, $"place_id={reader.GetString(1)}"));
            }

            return rows;
        }
    }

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
}