using Combustible.Api.Common.Time;
using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices;

/// <summary>
/// Recalculates the reference price of every zone and fuel after a CNE import. The median is
/// computed by SQL Server (<c>PERCENTILE_CONT(0.5)</c>) with the latest CNE price of each station,
/// so stations without a zone and prices not published by CNE do not count.
/// </summary>
public class ReferencePriceCalculator(AppDbContext db)
{
    /// <summary>Recalculates the reference prices of the Mexico City date of <paramref name="importedAt"/>.</summary>
    public Task RecalculateAsync(DateTimeOffset importedAt, CancellationToken cancellationToken)
    {
        var cutoff = DateOnly.FromDateTime(MexicoTime.ToLocal(importedAt));
        var before = MexicoTime.EndOfDay(cutoff);
        var origin = nameof(ReferencePriceOrigin.CneCalculated);

        FormattableString sql = $"""
            DROP TABLE IF EXISTS #ReferencePriceMedians;

            CREATE TABLE #ReferencePriceMedians (
                StateId uniqueidentifier NOT NULL,
                FuelTypeId uniqueidentifier NOT NULL,
                Price decimal(9,3) NOT NULL,
                StationCount int NOT NULL,
                PRIMARY KEY (StateId, FuelTypeId));

            WITH LatestPrices AS (
                SELECT s.StateId, p.FuelTypeId, p.Price,
                    ROW_NUMBER() OVER (PARTITION BY p.FuelStationId, p.FuelTypeId ORDER BY p.EffectiveAt DESC) AS Position
                FROM FuelPriceHistory p
                JOIN FuelStations s ON s.Id = p.FuelStationId
                WHERE s.StateId IS NOT NULL
                    AND p.DataSyncRunId IS NOT NULL
                    AND p.EffectiveAt < {before})
            INSERT INTO #ReferencePriceMedians (StateId, FuelTypeId, Price, StationCount)
            SELECT DISTINCT StateId, FuelTypeId,
                CAST(ROUND(PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Price) OVER (PARTITION BY StateId, FuelTypeId), 3) AS decimal(9,3)),
                COUNT(*) OVER (PARTITION BY StateId, FuelTypeId)
            FROM LatestPrices
            WHERE Position = 1;

            UPDATE rp
            SET rp.Price = m.Price, rp.StationCount = m.StationCount, rp.Origin = {origin}
            FROM ReferencePrices rp
            JOIN #ReferencePriceMedians m ON m.StateId = rp.StateId AND m.FuelTypeId = rp.FuelTypeId
            WHERE rp.CutoffDate = {cutoff}
                AND (rp.Price <> m.Price OR rp.StationCount <> m.StationCount OR rp.Origin <> {origin});

            DELETE rp
            FROM ReferencePrices rp
            WHERE rp.CutoffDate = {cutoff}
                AND NOT EXISTS (
                    SELECT 1 FROM #ReferencePriceMedians m
                    WHERE m.StateId = rp.StateId AND m.FuelTypeId = rp.FuelTypeId);

            INSERT INTO ReferencePrices (Id, StateId, FuelTypeId, CutoffDate, Price, StationCount, Origin)
            SELECT NEWID(), m.StateId, m.FuelTypeId, {cutoff}, m.Price, m.StationCount, {origin}
            FROM #ReferencePriceMedians m
            WHERE NOT EXISTS (
                SELECT 1 FROM ReferencePrices rp
                WHERE rp.StateId = m.StateId AND rp.FuelTypeId = m.FuelTypeId AND rp.CutoffDate = {cutoff});

            DROP TABLE #ReferencePriceMedians;
            """;

        return db.Database.ExecuteSqlAsync(sql, cancellationToken);
    }
}