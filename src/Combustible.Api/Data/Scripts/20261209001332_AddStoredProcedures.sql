-- Stored procedures and table types used by the API.
-- Run by migration 20261209001332_AddStoredProcedures (embedded in the assembly).
-- Do not edit once merged: change a procedure with a new script and a new migration.
-- It can also be run by hand in SSMS; it drops and recreates every object, so running it twice is safe.

DROP PROCEDURE IF EXISTS dbo.usp_RecalculateReferencePrices;
DROP PROCEDURE IF EXISTS dbo.usp_LocateCneStations;
DROP PROCEDURE IF EXISTS dbo.usp_ApplyCnePrices;
DROP PROCEDURE IF EXISTS dbo.usp_ApplyCneStations;
GO

DROP TYPE IF EXISTS dbo.CnePriceImport;
DROP TYPE IF EXISTS dbo.CneStationImport;
GO

CREATE TYPE dbo.CneStationImport AS TABLE (
    PlaceId nvarchar(20) NOT NULL PRIMARY KEY,
    CreId nvarchar(50) NULL,
    Name nvarchar(300) NOT NULL,
    Latitude decimal(9,6) NULL,
    Longitude decimal(9,6) NULL);
GO

CREATE TYPE dbo.CnePriceImport AS TABLE (
    RowNumber int NOT NULL,
    PlaceId nvarchar(20) NOT NULL,
    FuelTypeId uniqueidentifier NOT NULL,
    Price decimal(9,3) NOT NULL,
    PRIMARY KEY (PlaceId, FuelTypeId));
GO

CREATE PROCEDURE dbo.usp_ApplyCneStations
    @Stations dbo.CneStationImport READONLY,
    @RunId uniqueidentifier,
    @Now datetimeoffset,
    @User nvarchar(100),
    @Origin nvarchar(10)
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @updated int = 0, @added int = 0;

    -- A station does not move: invalid coordinates in a file keep the last valid ones.
    UPDATE s
    SET s.Name = t.Name, s.CreId = t.CreId,
        s.Latitude = COALESCE(t.Latitude, s.Latitude), s.Longitude = COALESCE(t.Longitude, s.Longitude),
        s.UpdatedAt = @Now, s.UpdatedBy = @User, s.LastDataSyncRunId = @RunId
    FROM FuelStations s
    JOIN @Stations t ON t.PlaceId = s.PlaceId
    WHERE EXISTS (
        SELECT s.Name, s.CreId, s.Latitude, s.Longitude
        EXCEPT
        SELECT t.Name, t.CreId, COALESCE(t.Latitude, s.Latitude), COALESCE(t.Longitude, s.Longitude));
    SET @updated = @@ROWCOUNT;

    INSERT INTO FuelStations (Id, PlaceId, CreId, Name, Latitude, Longitude, Origin, LastDataSyncRunId, CreatedAt, CreatedBy)
    SELECT NEWID(), t.PlaceId, t.CreId, t.Name, t.Latitude, t.Longitude, @Origin, @RunId, @Now, @User
    FROM @Stations t
    WHERE NOT EXISTS (SELECT 1 FROM FuelStations s WHERE s.PlaceId = t.PlaceId);
    SET @added = @@ROWCOUNT;

    SELECT @added AS Added, @updated AS Updated;
END
GO

CREATE PROCEDURE dbo.usp_ApplyCnePrices
    @Prices dbo.CnePriceImport READONLY,
    @RunId uniqueidentifier,
    @Now datetimeoffset
AS
BEGIN
    SET NOCOUNT ON;

    -- Only a price that differs from the latest one of that station and fuel is appended.
    INSERT INTO FuelPriceHistory (Id, FuelStationId, FuelTypeId, Price, EffectiveAt, DataSyncRunId)
    SELECT NEWID(), s.Id, p.FuelTypeId, p.Price, @Now, @RunId
    FROM @Prices p
    JOIN FuelStations s ON s.PlaceId = p.PlaceId
    OUTER APPLY (
        SELECT TOP (1) h.Price
        FROM FuelPriceHistory h
        WHERE h.FuelStationId = s.Id AND h.FuelTypeId = p.FuelTypeId
        ORDER BY h.EffectiveAt DESC) latest
    WHERE latest.Price IS NULL OR latest.Price <> p.Price;

    SELECT @@ROWCOUNT AS Added;
END
GO

CREATE PROCEDURE dbo.usp_LocateCneStations
    @Stations dbo.CneStationImport READONLY
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @located int = 0, @cleared int = 0;

    -- The state and municipality come from the INEGI polygons, never from the CNE file.
    -- The spatial index is forced: left to choose, SQL Server scans every polygon and the import times out.
    UPDATE s
    SET s.StateId = located.StateId, s.MunicipalityId = located.MunicipalityId
    FROM FuelStations s
    JOIN @Stations t ON t.PlaceId = s.PlaceId
    CROSS APPLY (
        SELECT TOP (1) m.StateId, m.Id AS MunicipalityId
        FROM GeoMunicipalities m WITH (INDEX(IX_GeoMunicipalities_Polygon))
        WHERE m.Polygon.STContains(s.Point) = 1
        ORDER BY m.Id) located
    WHERE s.StateId IS NULL OR s.StateId <> located.StateId
        OR s.MunicipalityId IS NULL OR s.MunicipalityId <> located.MunicipalityId;
    SET @located = @@ROWCOUNT;

    -- Coordinates with no INEGI polygon (invalid or outside Mexico) leave the station without a zone.
    UPDATE s
    SET s.StateId = NULL, s.MunicipalityId = NULL
    FROM FuelStations s
    JOIN @Stations t ON t.PlaceId = s.PlaceId
    WHERE (s.StateId IS NOT NULL OR s.MunicipalityId IS NOT NULL)
        AND NOT EXISTS (
            SELECT 1 FROM GeoMunicipalities m WITH (INDEX(IX_GeoMunicipalities_Polygon))
            WHERE m.Polygon.STContains(s.Point) = 1);
    SET @cleared = @@ROWCOUNT;

    SELECT @located AS Located, @cleared AS Cleared;
END
GO

CREATE PROCEDURE dbo.usp_RecalculateReferencePrices
    @CutoffDate date,
    @Before datetimeoffset,
    @Origin nvarchar(20)
AS
BEGIN
    SET NOCOUNT ON;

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
            AND p.EffectiveAt < @Before)
    INSERT INTO #ReferencePriceMedians (StateId, FuelTypeId, Price, StationCount)
    SELECT DISTINCT StateId, FuelTypeId,
        CAST(ROUND(PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Price) OVER (PARTITION BY StateId, FuelTypeId), 3) AS decimal(9,3)),
        COUNT(*) OVER (PARTITION BY StateId, FuelTypeId)
    FROM LatestPrices
    WHERE Position = 1;

    UPDATE rp
    SET rp.Price = m.Price, rp.StationCount = m.StationCount, rp.Origin = @Origin
    FROM ReferencePrices rp
    JOIN #ReferencePriceMedians m ON m.StateId = rp.StateId AND m.FuelTypeId = rp.FuelTypeId
    WHERE rp.CutoffDate = @CutoffDate
        AND (rp.Price <> m.Price OR rp.StationCount <> m.StationCount OR rp.Origin <> @Origin);

    DELETE rp
    FROM ReferencePrices rp
    WHERE rp.CutoffDate = @CutoffDate
        AND NOT EXISTS (
            SELECT 1 FROM #ReferencePriceMedians m
            WHERE m.StateId = rp.StateId AND m.FuelTypeId = rp.FuelTypeId);

    INSERT INTO ReferencePrices (Id, StateId, FuelTypeId, CutoffDate, Price, StationCount, Origin)
    SELECT NEWID(), m.StateId, m.FuelTypeId, @CutoffDate, m.Price, m.StationCount, @Origin
    FROM #ReferencePriceMedians m
    WHERE NOT EXISTS (
        SELECT 1 FROM ReferencePrices rp
        WHERE rp.StateId = m.StateId AND rp.FuelTypeId = m.FuelTypeId AND rp.CutoffDate = @CutoffDate);

    DROP TABLE #ReferencePriceMedians;
END
GO
