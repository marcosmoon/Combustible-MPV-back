-- Options required by the spatial and computed-column indexes.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRANSACTION;

DECLARE @updated int = 0;
DECLARE @inserted int = 0;

UPDATE InegiMunicipalitiesStage
SET Polygon = Polygon.MakeValid()
WHERE Polygon.STIsValid() = 0;

-- geography reads a clockwise ring (the shapefile convention) as "the whole globe except this area".
-- No municipality spans a hemisphere, so such a polygon is inside out.
UPDATE InegiMunicipalitiesStage
SET Polygon = Polygon.ReorientObject()
WHERE Polygon.EnvelopeAngle() >= 90;

-- Simplified to a 10 m tolerance: the full-detail borders make locating every station take minutes.
UPDATE InegiMunicipalitiesStage
SET Polygon = Polygon.Reduce(10).MakeValid();

UPDATE m
SET m.Name = stage.NOMGEO,
    m.Polygon = stage.Polygon
FROM GeoMunicipalities m
JOIN States s ON s.Id = m.StateId
JOIN InegiMunicipalitiesStage stage
    ON stage.CVE_ENT = s.CveEnt
    AND stage.CVE_MUN = m.CveMun;

SET @updated = @@ROWCOUNT;

INSERT INTO GeoMunicipalities (Id, StateId, CveMun, Name, Polygon)
SELECT NEWID(), s.Id, stage.CVE_MUN, stage.NOMGEO, stage.Polygon
FROM InegiMunicipalitiesStage stage
JOIN States s ON s.CveEnt = stage.CVE_ENT
WHERE NOT EXISTS (
    SELECT 1
    FROM GeoMunicipalities m
    WHERE m.StateId = s.Id AND m.CveMun = stage.CVE_MUN);

SET @inserted = @@ROWCOUNT;

DECLARE @total int = (SELECT COUNT(*) FROM InegiMunicipalitiesStage);
DECLARE @summary nvarchar(300) =
    N'INEGI MGN $(Version): ' + CAST(@inserted AS nvarchar(10)) + N' nuevos, '
    + CAST(@updated AS nvarchar(10)) + N' actualizados, ' + CAST(@total AS nvarchar(10)) + N' en el archivo';

INSERT INTO DataSyncHistory (
    Id,
    ExternalDataSourceId,
    Status,
    RequestedAt,
    StartedAt,
    FinishedAt,
    TotalRows,
    ImportedCount,
    NotApplicableCount,
    DiscardedCount,
    ErrorMessage,
    Summary,
    [Trigger],
    ScheduledFor,
    AttemptNumber)
VALUES (
    NEWID(),
    'c0a0e000-0000-0000-0000-000000000003',
    'Succeeded',
    SYSDATETIMEOFFSET(),
    SYSDATETIMEOFFSET(),
    SYSDATETIMEOFFSET(),
    @total,
    @inserted + @updated,
    0,
    0,
    NULL,
    @summary,
    'Manual',
    NULL,
    NULL);

DROP TABLE InegiMunicipalitiesStage;

COMMIT TRANSACTION;
