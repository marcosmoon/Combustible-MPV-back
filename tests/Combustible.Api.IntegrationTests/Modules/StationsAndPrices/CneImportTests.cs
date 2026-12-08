using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring;
using Combustible.Api.Modules.SourceMonitoring.Cne;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.StationsAndPrices.PriceImport;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices.ListReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.StationsAndPrices.Stations.PriceHistory;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Combustible.Api.IntegrationTests.Modules.StationsAndPrices;

[Collection(IntegrationCollection.Name)]
public class CneImportTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task InitializeAsync() => factory.ResetImportedDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static byte[] Xml(string places) => Encoding.UTF8.GetBytes($"<places>{places}</places>");

    private static string Station(string id, string name) =>
        $"<place place_id=\"{id}\"><name>{name}</name><cre_id>PL/{id}</cre_id><location><x>-99.7</x><y>20.3</y></location></place>";

    private static string Prices(string id, string regular) =>
        $"<place place_id=\"{id}\"><gas_price type=\"regular\">{regular}</gas_price></place>";

    private static CneFiles Files(string regular = "22.95") => new(
        Xml(Station("1", "ESTACION UNO") + Station("2", "ESTACION DOS")),
        Xml(Prices("1", regular) + Prices("2", "23.10")));

    private async Task<DataSyncRun> SyncAsync(CneFiles files)
    {
        factory.CneSource.Files = files;
        var response = await factory.CreateClient().PostAsync("/api/external-sources/cne/sync", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var requested = (await response.Content.ReadFromJsonAsync<RunResponse>(Json))!;

        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SyncRunProcessor>().ProcessNextAsync(CancellationToken.None);
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<DataSyncRun>()
            .AsNoTracking().SingleAsync(r => r.Id == requested.Id);
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<(int Stations, int Prices)> CountsAsync() => QueryAsync(async db =>
        (await db.Set<FuelStation>().CountAsync(), await db.Set<FuelPrice>().CountAsync()));

    private Task<Guid> StationIdAsync(string placeId) =>
        QueryAsync(db => db.Set<FuelStation>().Where(s => s.PlaceId == placeId).Select(s => s.Id).SingleAsync());

    [Fact]
    public async Task Sync_FirstImport_CreatesStationsAndPricesLinkedByPlaceId()
    {
        var run = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        Assert.Equal("Estaciones: 2 (2 nuevas, 0 actualizadas) · Precios: 2 (2 nuevos)", run.Summary);
        Assert.Equal((2, 2), await CountsAsync());
        var stationId = await StationIdAsync("1");
        var price = await QueryAsync(db => db.Set<FuelPrice>().SingleAsync(p => p.FuelStationId == stationId));
        Assert.Equal(22.95m, price.Price);
        Assert.Equal(FuelType.MagnaId, price.FuelTypeId);
        Assert.Equal(run.Id, price.DataSyncRunId);
    }

    [Fact]
    public async Task Sync_SameFilesTwice_SecondRunIsNoChanges()
    {
        await SyncAsync(Files());

        var second = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.NoChanges, second.Status);
        Assert.Equal((2, 2), await CountsAsync());
    }

    [Fact]
    public async Task Sync_ChangedPriceAndName_AppendsHistoryAndKeepsTheOldPrice()
    {
        await SyncAsync(Files());
        var changed = Files("24.00") with { Places = Xml(Station("1", "NUEVO NOMBRE") + Station("2", "ESTACION DOS")) };

        var run = await SyncAsync(changed);

        Assert.Equal("Estaciones: 2 (0 nuevas, 1 actualizadas) · Precios: 2 (1 nuevos)", run.Summary);
        var stationId = await StationIdAsync("1");
        var history = await factory.CreateClient()
            .GetFromJsonAsync<PagedResponse<FuelPriceResponse>>($"/api/fuel-stations/{stationId}/prices", Json);
        Assert.Equal([24.00m, 22.95m], history!.Items.Select(p => p.Price));
        Assert.All(history.Items, p => Assert.Equal("Magna", p.FuelTypeName));
    }

    [Fact]
    public async Task Sync_PriceWithoutStation_IsLoggedAndTheRestIsImported()
    {
        var files = Files() with { Prices = Xml(Prices("1", "22.95") + Prices("999", "22.00")) };

        var run = await SyncAsync(files);

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        Assert.Equal(1, run.DiscardedCount);
        var error = await QueryAsync(db => db.Set<DataSyncError>().SingleAsync(e => e.DataSyncRunId == run.Id));
        Assert.Equal(CnePriceImporter.OrphanPriceReason, error.Reason);
        Assert.Equal((2, 1), await CountsAsync());
    }

    [Fact]
    public async Task Sync_CorruptPricesFile_FailsAndLeavesStationsUntouched()
    {
        await SyncAsync(Files());
        var files = new CneFiles(Xml(Station("3", "ESTACION TRES")), Encoding.UTF8.GetBytes("<places><place"));

        var run = await SyncAsync(files);

        Assert.Equal(DataSyncStatus.Failed, run.Status);
        Assert.Contains(CneFiles.PricesFileName, run.ErrorMessage);
        Assert.Equal((2, 2), await CountsAsync());
    }

    [Fact]
    public async Task Sync_WhileAnotherSessionHoldsTheLock_Fails()
    {
        await using var connection = new SqlConnection(ApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using var holder = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var command = new SqlCommand(
            $"EXEC sp_getapplock @Resource = '{CneSourceImporter.LockResource}', @LockMode = 'Exclusive', @LockOwner = 'Transaction'",
            connection,
            holder);
        await command.ExecuteNonQueryAsync();

        var run = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.Failed, run.Status);
        Assert.Equal(SourceLock.BusyMessage, run.ErrorMessage);
        Assert.Equal((0, 0), await CountsAsync());
    }

    [Fact]
    public async Task PriceAtDate_ReturnsThePriceInForceOnThatMexicoCityDay()
    {
        await SyncAsync(Files());
        var stationId = await StationIdAsync("1");
        var before = MexicoTime.EndOfDay(new DateOnly(2026, 1, 10)).AddMinutes(-1);
        await QueryAsync(async db =>
        {
            db.Add(new FuelPrice { Id = Guid.NewGuid(), FuelStationId = stationId, FuelTypeId = FuelType.MagnaId, Price = 20m, EffectiveAt = before });
            return await db.SaveChangesAsync();
        });
        var client = factory.CreateClient();

        async Task<decimal?> MagnaOn(string date)
        {
            var prices = await client.GetFromJsonAsync<List<FuelPriceAtDateResponse>>($"/api/fuel-stations/{stationId}/prices/at?date={date}", Json);
            return prices!.Single(p => p.FuelTypeId == FuelType.MagnaId).Price;
        }

        Assert.Null(await MagnaOn("2026-01-09"));
        Assert.Equal(20m, await MagnaOn("2026-01-10"));
        Assert.Equal(22.95m, await MagnaOn("2099-01-01"));
    }

    [Fact]
    public async Task Stations_SearchByPermit_AndUnknownStationIsNotFound()
    {
        await SyncAsync(Files());
        var client = factory.CreateClient();

        var found = await client.GetFromJsonAsync<PagedResponse<FuelStationResponse>>("/api/fuel-stations?search=PL/2", Json);

        Assert.Equal("ESTACION DOS", Assert.Single(found!.Items).Name);
        var unknown = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/fuel-stations/{unknown}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/fuel-stations/{unknown}/prices")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/fuel-stations/{unknown}/prices/at?date=2026-01-01")).StatusCode);
    }

    [Fact]
    public async Task Sync_StationsInsideMunicipalityPolygon_GetItsStateAndMunicipality()
    {
        var (stateId, municipalityId) = await AddMunicipalityAsync();

        var run = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        Assert.EndsWith("Ubicación actualizada: 2", run.Summary);
        var stations = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().ToListAsync());
        Assert.Equal(2, stations.Count);
        Assert.All(stations, station =>
        {
            Assert.Equal(stateId, station.StateId);
            Assert.Equal(municipalityId, station.MunicipalityId);
        });
    }

    [Fact]
    public async Task Sync_StationsOutsideEveryPolygon_StayWithoutZoneAndKeepTheirPrices()
    {
        await AddMunicipalityAsync(polygonWkt: "POLYGON((10 10, 11 10, 11 11, 10 11, 10 10))");

        var run = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        var stations = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().ToListAsync());
        Assert.All(stations, station =>
        {
            Assert.Null(station.StateId);
            Assert.Null(station.MunicipalityId);
        });
        Assert.Equal((2, 2), await CountsAsync());
    }

    [Fact]
    public async Task Sync_SameFilesWithPolygonsTwice_SecondRunIsNoChanges()
    {
        await AddMunicipalityAsync();
        await SyncAsync(Files());

        var second = await SyncAsync(Files());

        Assert.Equal(DataSyncStatus.NoChanges, second.Status);
        var references = await QueryAsync(db => db.Set<ReferencePrice>().AsNoTracking().ToListAsync());
        Assert.NotEmpty(references);
        Assert.All(references, reference =>
        {
            Assert.Equal(23.025m, reference.Price);
            Assert.Equal(2, reference.StationCount);
        });
    }

    [Fact]
    public async Task Sync_StationThatLeavesEveryPolygon_LosesItsZoneAndKeepsItsPrices()
    {
        await AddMunicipalityAsync();
        await SyncAsync(Files());
        await QueryAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE GeoMunicipalities SET Polygon = geography::STGeomFromText('POLYGON((10 10, 11 10, 11 11, 10 11, 10 10))', 4326)"));

        var run = await SyncAsync(Files("24.00"));

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        Assert.EndsWith("Ubicación actualizada: 2", run.Summary);
        var stations = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().ToListAsync());
        Assert.All(stations, station =>
        {
            Assert.Null(station.StateId);
            Assert.Null(station.MunicipalityId);
        });
        Assert.Equal((2, 3), await CountsAsync());
        var lastImportAt = await QueryAsync(db => db.Set<FuelPrice>().MaxAsync(p => p.EffectiveAt));
        var lastCutoff = DateOnly.FromDateTime(MexicoTime.ToLocal(lastImportAt));
        var references = await QueryAsync(db => db.Set<ReferencePrice>().AsNoTracking().ToListAsync());
        Assert.DoesNotContain(references, reference => reference.CutoffDate == lastCutoff);
    }

    [Fact]
    public async Task Sync_DoesNotTouchTheStateOfAManualStation()
    {
        var (stateId, _) = await AddMunicipalityAsync();
        var manualId = Guid.NewGuid();
        await QueryAsync(async db =>
        {
            db.Add(new FuelStation
            {
                Id = manualId,
                Name = "ESTACION MANUAL",
                Latitude = 20.3m,
                Longitude = -99.7m,
                StateId = stateId,
                Origin = FuelStationOrigin.Manual,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "test",
            });
            return await db.SaveChangesAsync();
        });

        await SyncAsync(Files());

        var manual = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().SingleAsync(s => s.Id == manualId));
        Assert.Equal(stateId, manual.StateId);
        Assert.Null(manual.MunicipalityId);
    }

    [Fact]
    public async Task Sync_InvalidCoordinates_DoNotEraseTheStationOrItsPrices()
    {
        await AddMunicipalityAsync();
        var first = await SyncAsync(Files());
        var stationId = await StationIdAsync("1");
        var invalidPlace = Station("1", "ESTACION UNO").Replace("<x>-99.7</x>", "<x>no-es-numero</x>");
        var files = Files("25.00") with { Places = Xml(invalidPlace + Station("2", "ESTACION DOS")) };

        var run = await SyncAsync(files);

        Assert.Equal(DataSyncStatus.Succeeded, run.Status);
        Assert.Equal(0, run.DiscardedCount);
        var station = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().SingleAsync(s => s.Id == stationId));
        Assert.Equal(first.Id, station.LastDataSyncRunId);
        Assert.NotNull(station.StateId);
        Assert.Equal((20.3m, -99.7m), (station.Latitude, station.Longitude));
        var history = await factory.CreateClient()
            .GetFromJsonAsync<PagedResponse<FuelPriceResponse>>($"/api/fuel-stations/{stationId}/prices", Json);
        Assert.Equal([25.00m, 22.95m], history!.Items.Select(p => p.Price));
    }

    [Fact]
    public async Task Sync_NewStationWithInvalidCoordinates_IsSavedWithoutZoneAndLocatedOnceTheyArrive()
    {
        var (stateId, _) = await AddMunicipalityAsync();
        var invalidPlace = Station("1", "ESTACION UNO").Replace("<x>-99.7</x>", "<x>no-es-numero</x>");
        var files = Files() with { Places = Xml(invalidPlace + Station("2", "ESTACION DOS")) };

        await SyncAsync(files);

        var stationId = await StationIdAsync("1");
        var station = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().SingleAsync(s => s.Id == stationId));
        Assert.Null(station.Latitude);
        Assert.Null(station.StateId);
        Assert.Equal((2, 2), await CountsAsync());
        Assert.Equal(DataSyncStatus.NoChanges, (await SyncAsync(files)).Status);

        await SyncAsync(Files());

        station = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().SingleAsync(s => s.Id == stationId));
        Assert.Equal(20.3m, station.Latitude);
        Assert.Equal(stateId, station.StateId);
    }

    [Fact]
    public async Task Sync_StationsInAZone_CreateTheMedianReferencePrice()
    {
        var (stateId, _) = await AddMunicipalityAsync();
        var stateName = await QueryAsync(db => db.States.Where(s => s.Id == stateId).Select(s => s.Name).SingleAsync());

        await SyncAsync(Files());

        var prices = await factory.CreateClient().GetFromJsonAsync<PagedResponse<ReferencePriceResponse>>(
            $"/api/reference-prices?stateId={stateId}&fuelTypeId={FuelType.MagnaId}", Json);
        var reference = Assert.Single(prices!.Items);
        Assert.Equal(stateId, reference.StateId);
        Assert.Equal(stateName, reference.StateName);
        Assert.Equal(FuelType.MagnaId, reference.FuelTypeId);
        Assert.Equal("Magna", reference.FuelTypeName);
        Assert.Equal(23.025m, reference.Price);
        Assert.Equal(2, reference.StationCount);
        Assert.Equal(ReferencePriceOrigin.CneCalculated, reference.Origin);
        var effectiveAt = await QueryAsync(db => db.Set<FuelPrice>().MaxAsync(p => p.EffectiveAt));
        Assert.Equal(DateOnly.FromDateTime(MexicoTime.ToLocal(effectiveAt)), reference.CutoffDate);

        var premium = await factory.CreateClient().GetFromJsonAsync<PagedResponse<ReferencePriceResponse>>(
            $"/api/reference-prices?stateId={stateId}&fuelTypeId={FuelType.PremiumId}", Json);
        Assert.Empty(premium!.Items);
    }

    [Fact]
    public async Task Sync_StationsWithoutZone_DoNotCountForTheReference()
    {
        await AddMunicipalityAsync();
        var outside = Station("2", "ESTACION DOS").Replace("<x>-99.7</x><y>20.3</y>", "<x>10.5</x><y>10.5</y>");
        var files = Files() with { Places = Xml(Station("1", "ESTACION UNO") + outside) };

        await SyncAsync(files);

        var reference = await QueryAsync(db => db.Set<ReferencePrice>().AsNoTracking().SingleAsync());
        Assert.Equal(22.95m, reference.Price);
        Assert.Equal(1, reference.StationCount);
    }

    [Fact]
    public async Task Sync_ChangedPrice_RecalculatesTheReferenceOfTheSameCutoffDate()
    {
        var (stateId, _) = await AddMunicipalityAsync();
        await SyncAsync(Files());

        await SyncAsync(Files("24.00"));

        var lastImportAt = await QueryAsync(db => db.Set<FuelPrice>().MaxAsync(p => p.EffectiveAt));
        var lastCutoff = DateOnly.FromDateTime(MexicoTime.ToLocal(lastImportAt));
        var reference = await QueryAsync(db => db.Set<ReferencePrice>().AsNoTracking()
            .SingleAsync(r => r.StateId == stateId && r.FuelTypeId == FuelType.MagnaId && r.CutoffDate == lastCutoff));
        Assert.Equal(23.55m, reference.Price);
        Assert.Equal(2, reference.StationCount);
        Assert.Equal(1, await QueryAsync(db => db.Set<ReferencePrice>().CountAsync(r => r.CutoffDate == lastCutoff)));
    }

    [Fact]
    public async Task Sync_IgnoresPricesNotPublishedByCne()
    {
        var (stateId, _) = await AddMunicipalityAsync();
        var manualId = Guid.NewGuid();
        await QueryAsync(async db =>
        {
            db.Add(new FuelStation
            {
                Id = manualId,
                Name = "ESTACION MANUAL",
                StateId = stateId,
                Origin = FuelStationOrigin.Manual,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "test",
            });
            db.Add(new FuelPrice
            {
                Id = Guid.NewGuid(),
                FuelStationId = manualId,
                FuelTypeId = FuelType.MagnaId,
                Price = 99m,
                EffectiveAt = DateTimeOffset.UtcNow,
                DataSyncRunId = null,
            });
            return await db.SaveChangesAsync();
        });

        await SyncAsync(Files());

        var reference = await QueryAsync(db => db.Set<ReferencePrice>().AsNoTracking()
            .SingleAsync(r => r.StateId == stateId && r.FuelTypeId == FuelType.MagnaId));
        Assert.Equal(2, reference.StationCount);
        Assert.Equal(23.025m, reference.Price);
    }

    [Fact]
    public async Task Sync_OfTheInegiSource_IsRejectedBecauseItHasNoDownload()
    {
        var response = await factory.CreateClient().PostAsync("/api/external-sources/inegi-mgn/sync", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("La fuente no admite descarga.", await response.Content.ReadAsStringAsync());
    }

    private Task<(Guid StateId, Guid MunicipalityId)> AddMunicipalityAsync(
        string cveEnt = "22",
        string cveMun = "001",
        string polygonWkt = "POLYGON((-100 20, -99 20, -99 21, -100 21, -100 20))") =>
        QueryAsync(async db =>
        {
            var stateId = await db.Set<State>().Where(s => s.CveEnt == cveEnt).Select(s => s.Id).SingleAsync();
            var municipalityId = Guid.NewGuid();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO GeoMunicipalities (Id, StateId, CveMun, Name, Polygon) VALUES ({0}, {1}, {2}, {3}, geography::STGeomFromText({4}, 4326))",
                municipalityId, stateId, cveMun, $"MUNICIPIO {cveMun}", polygonWkt);
            return (stateId, municipalityId);
        });

    [Fact]
    public async Task Scheduler_AtSevenPm_RequestsTheFirstAttemptOnlyOnce()
    {
        // 19:00 in Mexico City is 01:00 UTC of the next day.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var scheduler = new SyncScheduler(db, clock, scope.ServiceProvider.GetRequiredService<IOptions<ExternalSourcesOptions>>());

        await scheduler.RequestDueRunsAsync(CancellationToken.None);
        await scheduler.RequestDueRunsAsync(CancellationToken.None);

        var run = await db.Set<DataSyncRun>().AsNoTracking().SingleAsync();
        Assert.Equal(ExternalDataSource.CneId, run.ExternalDataSourceId);
        Assert.Equal(SyncTrigger.Scheduled, run.Trigger);
        Assert.Equal(new DateOnly(2026, 12, 7), run.ScheduledFor);
        Assert.Equal(1, run.AttemptNumber);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}