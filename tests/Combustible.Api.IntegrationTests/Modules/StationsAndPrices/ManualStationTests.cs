using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.StationsAndPrices;

[Collection(IntegrationCollection.Name)]
public class ManualStationTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task InitializeAsync() => factory.ResetImportedDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_WithoutNameAndState_ReturnsFieldErrors()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/fuel-stations", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("name", problem!.Errors.Keys);
        Assert.Contains("stateId", problem.Errors.Keys);
    }

    [Fact]
    public async Task Create_WithUnknownState_ReturnsErrorOnStateId()
    {
        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("stateId", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Create_WithOnlyOneCoordinate_ReturnsTheMissingCoordinateError()
    {
        var stateId = await StateIdAsync();
        var client = factory.CreateClient();

        var onlyLongitude = await client.PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId, longitude = -99.7m });
        var onlyLatitude = await client.PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId, latitude = 20.3m });

        Assert.Equal(HttpStatusCode.BadRequest, onlyLongitude.StatusCode);
        Assert.Contains("latitude", (await onlyLongitude.Content.ReadFromJsonAsync<ProblemResponse>(Json))!.Errors.Keys);
        Assert.Equal(HttpStatusCode.BadRequest, onlyLatitude.StatusCode);
        Assert.Contains("longitude", (await onlyLatitude.Content.ReadFromJsonAsync<ProblemResponse>(Json))!.Errors.Keys);
    }

    [Fact]
    public async Task Create_WithOutOfRangeCoordinates_ReturnsRangeErrors()
    {
        var stateId = await StateIdAsync();

        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId, latitude = 91m, longitude = -181m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("latitude", problem!.Errors.Keys);
        Assert.Contains("longitude", problem.Errors.Keys);
    }

    [Fact]
    public async Task Create_ManualStation_UsesItsStateAsZone_AndHasNoPrices()
    {
        var stateId = await StateIdAsync();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId, creId = (string?)null, latitude = (decimal?)null, longitude = (decimal?)null });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var station = (await response.Content.ReadFromJsonAsync<FuelStationResponse>(Json))!;
        Assert.Equal($"/api/fuel-stations/{station.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal("ESTACION MANUAL", station.Name);
        Assert.Null(station.PlaceId);
        Assert.Null(station.CreId);
        Assert.Null(station.Latitude);
        Assert.Null(station.Longitude);
        Assert.Equal(stateId, station.StateId);
        Assert.Equal("Querétaro", station.StateName);
        Assert.Equal("Querétaro", station.ZoneName);
        Assert.Null(station.MunicipalityId);
        Assert.Null(station.MunicipalityName);
        Assert.Equal(FuelStationOrigin.Manual, station.Origin);

        var saved = await QueryAsync(db => db.Set<FuelStation>().AsNoTracking().SingleAsync(s => s.Id == station.Id));
        Assert.Equal("test-superadmin", saved.CreatedBy);
        Assert.Equal(0, await QueryAsync(db => db.Set<FuelPrice>().CountAsync(p => p.FuelStationId == station.Id)));

        var listed = await client.GetFromJsonAsync<PagedResponse<FuelStationResponse>>("/api/fuel-stations?search=MANUAL", Json);
        var item = Assert.Single(listed!.Items, s => s.Id == station.Id);
        Assert.Equal("Querétaro", item.StateName);
        Assert.Equal(FuelStationOrigin.Manual, item.Origin);
    }

    [Fact]
    public async Task Create_WithPermitAndCoordinates_TrimsTextAndSavesThem()
    {
        var stateId = await StateIdAsync();

        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "  ESTACION MANUAL  ", stateId, creId = "  PL/123  ", latitude = 20.3m, longitude = -99.7m });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var station = (await response.Content.ReadFromJsonAsync<FuelStationResponse>(Json))!;
        Assert.Equal("ESTACION MANUAL", station.Name);
        Assert.Equal("PL/123", station.CreId);
        Assert.Equal(20.3m, station.Latitude);
        Assert.Equal(-99.7m, station.Longitude);
    }

    [Theory]
    [InlineData(FuelStationOrigin.Cne)]
    [InlineData(FuelStationOrigin.Manual)]
    public async Task Create_WithPermitOfAnExistingStation_ReturnsErrorOnCreId(FuelStationOrigin origin)
    {
        var stateId = await StateIdAsync();
        await QueryAsync(async db =>
        {
            db.Add(new FuelStation
            {
                Id = Guid.NewGuid(),
                PlaceId = origin == FuelStationOrigin.Cne ? "300" : null,
                CreId = "PL/123",
                Name = "ESTACION EXISTENTE",
                Origin = origin,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "test",
            });
            return await db.SaveChangesAsync();
        });

        var response = await factory.CreateClient().PostAsJsonAsync(
            "/api/fuel-stations",
            new { name = "ESTACION MANUAL", stateId, creId = "  pl/123  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("ESTACION EXISTENTE", Assert.Single(problem!.Errors["creId"]));
        Assert.Equal(1, await QueryAsync(db => db.Set<FuelStation>().CountAsync(s => s.CreId == "PL/123")));
    }

    [Fact]
    public async Task List_ShowsStateMunicipalityZoneAndOrigin_AndFiltersWithoutZone()
    {
        var (stateId, municipalityId) = await AddMunicipalityAsync();
        var locatedId = Guid.NewGuid();
        var withoutZoneId = Guid.NewGuid();
        await QueryAsync(async db =>
        {
            db.Add(new FuelStation
            {
                Id = locatedId,
                PlaceId = "100",
                Name = "ESTACION CON ZONA",
                Latitude = 20.3m,
                Longitude = -99.7m,
                StateId = stateId,
                MunicipalityId = municipalityId,
                Origin = FuelStationOrigin.Cne,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "test",
            });
            db.Add(new FuelStation
            {
                Id = withoutZoneId,
                PlaceId = "200",
                Name = "ESTACION SIN ZONA",
                Origin = FuelStationOrigin.Cne,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "test",
            });
            return await db.SaveChangesAsync();
        });
        var client = factory.CreateClient();

        var all = await client.GetFromJsonAsync<PagedResponse<FuelStationResponse>>("/api/fuel-stations?search=ESTACION", Json);
        Assert.Equal(2, all!.Total);
        var located = Assert.Single(all.Items, s => s.Id == locatedId);
        Assert.Equal(stateId, located.StateId);
        Assert.Equal("Querétaro", located.StateName);
        Assert.Equal("Querétaro", located.ZoneName);
        Assert.Equal(municipalityId, located.MunicipalityId);
        Assert.Equal("MUNICIPIO 001", located.MunicipalityName);
        Assert.Equal(FuelStationOrigin.Cne, located.Origin);
        var withoutZone = Assert.Single(all.Items, s => s.Id == withoutZoneId);
        Assert.Null(withoutZone.StateId);
        Assert.Null(withoutZone.StateName);
        Assert.Null(withoutZone.ZoneName);
        Assert.Null(withoutZone.MunicipalityName);

        var detail = await client.GetFromJsonAsync<FuelStationResponse>($"/api/fuel-stations/{locatedId}", Json);
        Assert.Equal("Querétaro", detail!.StateName);
        Assert.Equal("MUNICIPIO 001", detail.MunicipalityName);

        var filtered = await client.GetFromJsonAsync<PagedResponse<FuelStationResponse>>(
            "/api/fuel-stations?withoutZone=true&search=ESTACION", Json);
        Assert.Equal(withoutZoneId, Assert.Single(filtered!.Items).Id);
    }

    private Task<Guid> StateIdAsync(string cveEnt = "22") =>
        QueryAsync(db => db.Set<State>().Where(s => s.CveEnt == cveEnt).Select(s => s.Id).SingleAsync());

    private Task<(Guid StateId, Guid MunicipalityId)> AddMunicipalityAsync() =>
        QueryAsync(async db =>
        {
            var stateId = await db.Set<State>().Where(s => s.CveEnt == "22").Select(s => s.Id).SingleAsync();
            var municipalityId = Guid.NewGuid();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO GeoMunicipalities (Id, StateId, CveMun, Name, Polygon) VALUES ({0}, {1}, {2}, {3}, geography::STGeomFromText({4}, 4326))",
                municipalityId, stateId, "001", "MUNICIPIO 001", "POLYGON((-100 20, -99 20, -99 21, -100 21, -100 20))");
            return (stateId, municipalityId);
        });

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private sealed record ProblemResponse(Dictionary<string, string[]> Errors);
}