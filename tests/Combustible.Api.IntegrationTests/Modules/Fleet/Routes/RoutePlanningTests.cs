using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Assignments;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.RouteProvider;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.AspNetCore.Hosting;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Routes;

[Collection(IntegrationCollection.Name)]
public class RoutePlanningTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private HttpClient superadmin = null!;
    private Guid companyA;
    private Guid companyB;
    private Guid cdmx;
    private Guid puebla;
    private Guid aveo;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        factory.RouteProvider.Reset();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
        factory.CorporateDirectory.Users["empresa-a"] =
        [
            new CorporateUser("user-ana", "Ana", null),
            new CorporateUser("user-beto", "Beto", null),
        ];
        cdmx = await CreateLocationAsync(companyA, "Oficina CDMX", 19.43m, -99.13m);
        puebla = await CreateLocationAsync(companyA, "Puebla", 19.04m, -98.2m);
        var model = await ReadAsync<VehicleModelResponse>(await superadmin.PostAsJsonAsync("/api/vehicle-models", new
        {
            brand = "Chevrolet",
            model = "Aveo",
            year = 2024,
            fuelTypeId = FuelType.MagnaId,
            combinedKmPerLiter = 14m,
            tankLiters = 41m,
        }));
        aveo = (await ReadAsync<VehicleResponse>(
            await SendAsync(HttpMethod.Post, "/api/vehicles", companyA, new { plate = "AAA-111", vehicleModelId = model.Id }))).Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Search_ReturnsCandidates_And503WhenTheProviderFails()
    {
        var found = await ReadAsync<List<PlaceCandidate>>(await SendAsync(HttpMethod.Get, "/api/locations/search?query=Puebla", companyA));
        factory.RouteProvider.Unavailable = true;
        var failed = await SendAsync(HttpMethod.Get, "/api/locations/search?query=Puebla", companyA);

        Assert.Equal("place-1", Assert.Single(found).PlaceId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
    }

    [Fact]
    public async Task FromPlace_ReusesTheLocationOfThePlace_AndIsIsolatedByCompany()
    {
        var place = new { name = "Puebla", latitude = 19.04m, longitude = -98.2m, placeId = "place-9" };

        var first = await ReadAsync<LocationResponse>(await SendAsync(HttpMethod.Post, "/api/locations/from-place", companyA, place));
        var again = await ReadAsync<LocationResponse>(await SendAsync(HttpMethod.Post, "/api/locations/from-place", companyA, place));
        var other = await ReadAsync<LocationResponse>(await SendAsync(HttpMethod.Post, "/api/locations/from-place", companyB, place));

        Assert.Equal(first.Id, again.Id);
        // "Puebla" is already taken in company A.
        Assert.Equal("Puebla (2)", first.Name);
        Assert.NotEqual(first.Id, other.Id);
        Assert.Equal("Puebla", other.Name);
    }

    [Fact]
    public async Task SortStops_GoesToTheClosestFirst_AndIgnoresOtherCompanies()
    {
        var near = await CreateLocationAsync(companyA, "Cerca", 19.40m, -99.10m);
        var body = new { originId = cdmx, stopIds = new[] { puebla, near } };

        var own = await ReadAsync<SortStopsResponse>(await SendAsync(HttpMethod.Post, "/api/routes/sort-stops", companyA, body));
        var other = await ReadAsync<SortStopsResponse>(await SendAsync(HttpMethod.Post, "/api/routes/sort-stops", companyB, body));

        Assert.Equal([near, puebla], own.StopIds);
        Assert.Equal([puebla, near], other.StopIds);
    }

    [Fact]
    public async Task Alternatives_CanBeChosenAndSaved_AndAreIsolatedByCompany()
    {
        var pair = new { originId = cdmx, destinationId = puebla };

        var ways = await ReadAsync<List<RouteLegResponse>>(await SendAsync(HttpMethod.Post, "/api/routes/alternatives", companyA, pair));
        var other = await SendAsync(HttpMethod.Post, "/api/routes/alternatives", companyB, pair);
        var saved = await ReadAsync<RouteResponse>(await SendAsync(HttpMethod.Post, "/api/routes", companyA, new
        {
            originId = cdmx,
            destinationId = puebla,
            calculate = true,
            legDistancesKm = new[] { ways[1].DistanceKm },
        }));

        Assert.Equal([205m, 225m], ways.Select(w => w.DistanceKm));
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Equal(225m, saved.DistanceKm);
        Assert.Equal(0m, saved.TollAmount);
    }

    [Fact]
    public async Task Location_WithOnlyLatitude_IsRejected()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/locations", companyA, new { name = "Media", latitude = 19m });

        Assert.Contains("longitude", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Preview_EstimatesLegsTollsAndFuelWithTheFixedPrice()
    {
        await SetSettingsAsync(companyA, fixedPrice: 24m);

        var preview = await ReadAsync<RoutePreviewResponse>(await SendAsync(HttpMethod.Post, "/api/routes/preview", companyA, new
        {
            originId = cdmx,
            destinationId = cdmx,
            stops = new[] { new { locationId = puebla, overnight = true } },
            vehicleId = aveo,
        }));

        Assert.Equal((410m, 120, 200m), (preview.DistanceKm, preview.Minutes, preview.TollAmount));
        Assert.Equal(["Oficina CDMX", "Puebla"], preview.Legs.Select(l => l.FromName));
        Assert.Equal(
            (14m, 29.29m, 24m, FuelPriceOrigin.CompanyFixed, 702.86m),
            (preview.Fuel!.KmPerLiter, preview.Fuel.Liters, preview.Fuel.PricePerLiter, preview.Fuel.PriceOrigin, preview.Fuel.FuelCost));
    }

    [Fact]
    public async Task Preview_WithoutAnyPrice_LeavesTheCostEmpty_AndUnknownTollsHaveNoTotal()
    {
        factory.RouteProvider.LegToll = null;

        var preview = await ReadAsync<RoutePreviewResponse>(await SendAsync(HttpMethod.Post, "/api/routes/preview", companyA, new
        {
            originId = cdmx,
            destinationId = puebla,
            vehicleId = aveo,
        }));

        Assert.Null(preview.TollAmount);
        Assert.Equal(RouteDataSource.Unknown, Assert.Single(preview.Legs).TollSource);
        Assert.Null(preview.Fuel!.PricePerLiter);
        Assert.Null(preview.Fuel.FuelCost);
    }

    [Fact]
    public async Task Preview_WithLocationsOfAnotherCompany_IsRejected()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/routes/preview", companyB, new { originId = cdmx, destinationId = puebla });

        Assert.Equal(RouteService.MissingLocationMessage, Assert.Single((await ErrorsAsync(response))["originId"]));
    }

    [Fact]
    public async Task Save_Calculated_StoresLegsAndReusesThemUntilThePlacesChange()
    {
        var created = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla semanal"));
        var renamed = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Put, $"/api/routes/{created.Id}", "Lunes"));

        Assert.Equal((410m, 120, 200m, RouteDataSource.Provider), (created.DistanceKm, created.EstimatedMinutes, created.TollAmount, created.DistanceSource));
        Assert.True(Assert.Single(created.Stops).Overnight);
        Assert.Equal(2, renamed.Legs.Count);
        Assert.Equal("Lunes", renamed.Name);
        Assert.Equal(1, factory.RouteProvider.ComputeCalls);

        await SetSettingsAsync(companyA, allowTollRoads: false);
        (await SaveRouteAsync(HttpMethod.Put, $"/api/routes/{created.Id}", "Lunes")).EnsureSuccessStatusCode();

        Assert.Equal(2, factory.RouteProvider.ComputeCalls);
        Assert.True(factory.RouteProvider.LastAvoidTolls);
    }

    [Fact]
    public async Task Save_WithAManualTollForAnUnknownOne_CompletesTheTotal()
    {
        factory.RouteProvider.LegToll = null;

        var route = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla", [120m, 80m]));

        Assert.Equal(200m, route.TollAmount);
        Assert.All(route.Legs, leg => Assert.Equal(RouteDataSource.Manual, leg.TollSource));
    }

    [Fact]
    public async Task Search_OverTheLimit_Returns429()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting(RouteProviderRateLimit.PermitsSetting, "1"));
        var client = limited.CreateClient();
        client.DefaultRequestHeaders.Add(CurrentCompany.HeaderName, companyA.ToString());

        var first = await client.GetAsync("/api/locations/search?query=Puebla");
        var second = await client.GetAsync("/api/locations/search?query=Puebla");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.TooManyRequests), (first.StatusCode, second.StatusCode));
    }

    [Fact]
    public async Task Save_AfterCorrectingALocation_RecalculatesAndKeepsTheManualTolls()
    {
        factory.RouteProvider.LegToll = null;
        var created = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla", [120m, 80m]));
        (await SendAsync(HttpMethod.Put, $"/api/locations/{puebla}", companyA, new { name = "Puebla", latitude = 19.1m, longitude = -98.3m }))
            .EnsureSuccessStatusCode();
        factory.RouteProvider.LegKm = 210m;

        var updated = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Put, $"/api/routes/{created.Id}", "Puebla"));

        Assert.Equal(2, factory.RouteProvider.ComputeCalls);
        Assert.Equal((420m, 200m), (updated.DistanceKm, updated.TollAmount));
    }

    [Fact]
    public async Task Assignment_ClosedTrip_CannotChangeUntilItIsReopened()
    {
        var trip = await CreateAssignmentAsync();
        var url = $"/api/assignments/{trip.Id}";
        await SendAsync(HttpMethod.Put, $"{url}/odometer", companyA, new { odometerStart = 0, odometerEnd = 410 });
        var moved = new { date = "2026-12-22", driverId = trip.DriverId, vehicleId = trip.VehicleId, routeId = trip.RouteId };

        var rejected = await SendAsync(HttpMethod.Put, url, companyA, moved);
        await SendAsync(HttpMethod.Put, $"{url}/odometer", companyA, new { odometerStart = 0 });
        var accepted = await SendAsync(HttpMethod.Put, url, companyA, moved);

        Assert.Equal(AssignmentService.ClosedTripMessage, Assert.Single((await ErrorsAsync(rejected))["date"]));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Save_WhenTheProviderFails_SavesNothing_ButAManualDistanceWorks()
    {
        factory.RouteProvider.Unavailable = true;

        var failed = await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla");
        var manual = await ReadAsync<RouteResponse>(await SendAsync(HttpMethod.Post, "/api/routes", companyA, new
        {
            originId = cdmx,
            destinationId = puebla,
            distanceKm = 130m,
        }));

        Assert.Equal(GoogleRouteProvider.UnavailableMessage, Assert.Single((await ErrorsAsync(failed))["calculate"]));
        Assert.Equal((RouteDataSource.Manual, 130m), (manual.DistanceSource, manual.DistanceKm));
        Assert.Empty(manual.Legs);
    }

    [Fact]
    public async Task Save_WithoutCoordinates_NamesTheLocation()
    {
        var plain = await CreateLocationAsync(companyA, "Bodega", null, null);

        var response = await SendAsync(HttpMethod.Post, "/api/routes", companyA, new { originId = cdmx, destinationId = plain, calculate = true });

        Assert.Contains("Bodega", Assert.Single((await ErrorsAsync(response))["calculate"]));
    }

    [Theory]
    [InlineData(432, TripStatus.WithinMargin)]
    [InlineData(460, TripStatus.NeedsExplanation)]
    [InlineData(360, TripStatus.NeedsExplanation)]
    public async Task Trip_ComparesOdometerWithThePlannedKm(int realKm, TripStatus expected)
    {
        var assignment = await CreateAssignmentAsync();

        var trip = await ReadAsync<AssignmentResponse>(await SendAsync(HttpMethod.Put, $"/api/assignments/{assignment.Id}/odometer", companyA, new
        {
            odometerStart = 1000,
            odometerEnd = 1000 + realKm,
        }));

        Assert.Equal((410m, realKm, expected), (trip.PlannedKm, trip.RealKm, trip.Status));
    }

    [Fact]
    public async Task Trip_WithAnExplanation_IsExplained_AndKeepsItsPlanAndMargin()
    {
        var assignment = await CreateAssignmentAsync();
        var url = $"/api/assignments/{assignment.Id}/odometer";
        await SendAsync(HttpMethod.Put, url, companyA, new { odometerStart = 0, odometerEnd = 460 });
        await SetSettingsAsync(companyA, margin: 50m);

        var trip = await ReadAsync<AssignmentResponse>(await SendAsync(HttpMethod.Put, url, companyA, new
        {
            odometerStart = 0,
            odometerEnd = 460,
            explanation = "Desvío por obra",
        }));

        Assert.Equal((TripStatus.Explained, 12.2m, "Desvío por obra"), (trip.Status, trip.DeviationPercent, trip.Explanation));
    }

    [Fact]
    public async Task Trip_RejectsAReturnBelowTheDeparture()
    {
        var assignment = await CreateAssignmentAsync();

        var response = await SendAsync(HttpMethod.Put, $"/api/assignments/{assignment.Id}/odometer", companyA, new { odometerStart = 10, odometerEnd = 9 });

        Assert.Contains("odometerEnd", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Assignment_RejectsASecondOneForTheDriverOrVehicleThatDay()
    {
        var first = await CreateAssignmentAsync();

        var response = await SendAsync(HttpMethod.Post, "/api/assignments", companyA, new
        {
            date = first.Date,
            driverId = first.DriverId,
            vehicleId = first.VehicleId,
            routeId = first.RouteId,
        });

        Assert.Equal(["driverId", "vehicleId"], (await ErrorsAsync(response)).Keys.Order());
    }

    [Fact]
    public async Task Assignment_IsIsolatedByCompany()
    {
        var assignment = await CreateAssignmentAsync();

        var list = await ReadAsync<PagedResponse<AssignmentResponse>>(await SendAsync(HttpMethod.Get, "/api/assignments", companyB));
        var update = await SendAsync(HttpMethod.Put, $"/api/assignments/{assignment.Id}/odometer", companyB, new { odometerStart = 1 });
        var create = await SendAsync(HttpMethod.Post, "/api/assignments", companyB, new
        {
            date = assignment.Date,
            driverId = assignment.DriverId,
            vehicleId = assignment.VehicleId,
            routeId = assignment.RouteId,
        });

        Assert.Empty(list.Items);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(["driverId", "routeId", "vehicleId"], (await ErrorsAsync(create)).Keys.Order());
    }

    [Fact]
    public async Task Import_CreatesTheAssignmentsAndIsIdempotent()
    {
        await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla"));
        await SendAsync(HttpMethod.Post, "/api/drivers", companyA, new { corporateUserId = "user-ana" });
        var rows = new[] { new { date = "2026-12-21", driver = "ana", plate = "aaa-111", route = "PUEBLA" } };

        var first = await ReadAsync<ImportAssignmentsResponse>(await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyA, new { rows }));
        var second = await ReadAsync<ImportAssignmentsResponse>(await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyA, new { rows }));

        Assert.Equal((1, 1, 0), (first.Imported, first.Created, first.Updated));
        Assert.Equal((1, 0, 1), (second.Imported, second.Created, second.Updated));
        Assert.Equal(1, (await ReadAsync<PagedResponse<AssignmentResponse>>(await SendAsync(HttpMethod.Get, "/api/assignments", companyA))).Total);
    }

    [Fact]
    public async Task Import_ReportsTheErrorsByRowAndKeepsTheValidOnes()
    {
        await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla"));
        await SendAsync(HttpMethod.Post, "/api/drivers", companyA, new { corporateUserId = "user-ana" });
        await SendAsync(HttpMethod.Post, "/api/drivers", companyA, new { corporateUserId = "user-beto" });

        var response = await ReadAsync<ImportAssignmentsResponse>(await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyA, new
        {
            rows = new object[]
            {
                new { date = "2026-12-21", driver = "Ana", plate = "AAA-111", route = "Puebla" },
                new { date = "2026-12-21", driver = "Nadie", plate = "AAA-111", route = "Puebla" },
                new { date = "2026-12-21", driver = "Beto", plate = "ZZZ-999", route = "Puebla" },
                new { date = "2026-12-21", driver = "Beto", plate = "AAA-111", route = "Puebla" },
                new { date = "2026-12-21", driver = "Beto", plate = "AAA-111", route = "Nunca" },
            },
        }));

        Assert.Equal(1, response.Imported);
        Assert.Equal([2, 3, 4, 5], response.Errors.Select(e => e.Row));
        Assert.Contains("conductor", response.Errors[0].Message);
        Assert.Contains("vehículo", response.Errors[1].Message);
        Assert.Contains(AssignmentService.VehicleTakenMessage, response.Errors[2].Message);
        Assert.Contains("ruta", response.Errors[3].Message);
    }

    [Fact]
    public async Task Import_WithoutRowsOrOverTheLimit_ReturnsBadRequest()
    {
        var empty = await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyA, new { rows = Array.Empty<object>() });
        var tooMany = await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyA, new
        {
            rows = Enumerable.Range(0, AssignmentImportService.MaxRows + 1)
                .Select(_ => new { date = "2026-12-21", driver = "Ana", plate = "AAA-111", route = "Puebla" })
                .ToArray(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    [Fact]
    public async Task Import_IsIsolatedByCompany()
    {
        await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla"));
        await SendAsync(HttpMethod.Post, "/api/drivers", companyA, new { corporateUserId = "user-ana" });

        var response = await ReadAsync<ImportAssignmentsResponse>(await SendAsync(HttpMethod.Post, "/api/assignments/batch", companyB, new
        {
            rows = new[] { new { date = "2026-12-21", driver = "Ana", plate = "AAA-111", route = "Puebla" } },
        }));

        Assert.Equal(0, response.Imported);
        Assert.Single(response.Errors);
        Assert.Empty((await ReadAsync<PagedResponse<AssignmentResponse>>(await SendAsync(HttpMethod.Get, "/api/assignments", companyA))).Items);
    }

    [Fact]
    public async Task Week_ListsTheDriversAndDeleteFreesAnUnstartedTrip()
    {
        var assignment = await CreateAssignmentAsync();

        var week = await ReadAsync<WeekResponse>(await SendAsync(HttpMethod.Get, $"/api/assignments/week?date={assignment.Date:yyyy-MM-dd}", companyA));
        var otherCompany = await ReadAsync<WeekResponse>(await SendAsync(HttpMethod.Get, $"/api/assignments/week?date={assignment.Date:yyyy-MM-dd}", companyB));
        var cell = week.Drivers.Single().Days.Single(d => d.AssignmentId == assignment.Id);
        var foreignDelete = await SendAsync(HttpMethod.Delete, $"/api/assignments/{assignment.Id}", companyB);
        var deleted = await SendAsync(HttpMethod.Delete, $"/api/assignments/{assignment.Id}", companyA);

        Assert.Equal("AAA-111", cell.VehiclePlate);
        Assert.Empty(otherCompany.Drivers);
        Assert.Equal(HttpStatusCode.NotFound, foreignDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty((await ReadAsync<PagedResponse<AssignmentResponse>>(await SendAsync(HttpMethod.Get, "/api/assignments", companyA))).Items);
    }

    [Fact]
    public async Task Delete_RejectsATripThatAlreadyHasOdometer()
    {
        var assignment = await CreateAssignmentAsync();
        (await SendAsync(HttpMethod.Put, $"/api/assignments/{assignment.Id}/odometer", companyA, new { odometerStart = 100 })).EnsureSuccessStatusCode();

        var response = await SendAsync(HttpMethod.Delete, $"/api/assignments/{assignment.Id}", companyA);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<AssignmentResponse> CreateAssignmentAsync()
    {
        var route = await ReadAsync<RouteResponse>(await SaveRouteAsync(HttpMethod.Post, "/api/routes", "Puebla"));
        var driver = await ReadAsync<DriverResponse>(
            await SendAsync(HttpMethod.Post, "/api/drivers", companyA, new { corporateUserId = "user-ana" }));
        return await ReadAsync<AssignmentResponse>(await SendAsync(HttpMethod.Post, "/api/assignments", companyA, new
        {
            date = "2026-12-21",
            driverId = driver.Id,
            vehicleId = aveo,
            routeId = route.Id,
        }));
    }

    private Task<HttpResponseMessage> SaveRouteAsync(HttpMethod method, string url, string name, decimal[]? legTolls = null) =>
        SendAsync(method, url, companyA, new
        {
            name,
            originId = cdmx,
            destinationId = cdmx,
            stops = new[] { new { locationId = puebla, overnight = true } },
            calculate = true,
            legTolls,
        });

    private async Task SetSettingsAsync(Guid companyId, decimal? fixedPrice = null, bool allowTollRoads = true, decimal margin = 10m)
    {
        var current = await ReadAsync<ClientSettingsResponse>(await superadmin.GetAsync($"/api/clients/{companyId}/settings"));
        var response = await superadmin.PutAsJsonAsync($"/api/clients/{companyId}/settings", current with
        {
            FixedPricePerLiter = fixedPrice,
            AllowTollRoads = allowTollRoads,
            DeviationMarginPercent = margin,
        }, Json);
        response.EnsureSuccessStatusCode();
    }

    private async Task<Guid> CreateLocationAsync(Guid companyId, string name, decimal? latitude, decimal? longitude) =>
        (await ReadAsync<LocationResponse>(
            await SendAsync(HttpMethod.Post, "/api/locations", companyId, new { name, latitude, longitude }))).Id;

    private async Task<Guid> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        return (await ReadAsync<ClientResponse>(await superadmin.PostAsJsonAsync("/api/clients", new { externalId }))).Id;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Guid companyId, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(CurrentCompany.HeaderName, companyId.ToString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return superadmin.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    private static async Task<IDictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>(Json)!;
    }
}