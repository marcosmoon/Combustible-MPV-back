using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Vehicles;

[Collection(IntegrationCollection.Name)]
public class VehiclesTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private HttpClient superadmin = null!;
    private ClientResponse companyA = null!;
    private ClientResponse companyB = null!;
    private VehicleModelResponse model = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
        model = await ReadAsync<VehicleModelResponse>(await superadmin.PostAsJsonAsync("/api/vehicle-models", new
        {
            brand = "Nissan",
            model = "Versa",
            year = 2024,
            fuelTypeId = FuelType.MagnaId,
            combinedKmPerLiter = 15m,
            tankLiters = 41m,
        }));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_CopiesTheModelData_AndTheVehicleIsBornActive()
    {
        var response = await CreateAsync(companyA.Id, "ABC-123");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var vehicle = await ReadAsync<VehicleResponse>(response);
        Assert.Equal(
            ("ABC-123", "Nissan", "Versa", 2024, "Magna", 41m, 15m, true),
            (vehicle.Plate, vehicle.Brand, vehicle.Model, vehicle.Year, vehicle.FuelTypeName, vehicle.TankLiters, vehicle.CombinedKmPerLiter, vehicle.Active));
        Assert.Equal((VehicleValueSource.Catalog, VehicleValueSource.Catalog), (vehicle.TankSource, vehicle.PerformanceSource));
        Assert.Null(vehicle.KmPerDay);
        Assert.Equal(120m, vehicle.EffectiveKmPerDay);
        Assert.Equal(VehicleKmPerDaySource.CompanyDefault, vehicle.KmPerDaySource);
        Assert.Equal($"/api/vehicles/{vehicle.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_NormalizesThePlate_LowercaseAndSpaces()
    {
        var response = await SendAsync(superadmin, HttpMethod.Post, "/api/vehicles", companyA.Id, new { plate = "  abc-123 ", vehicleModelId = model.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("ABC-123", (await ReadAsync<VehicleResponse>(response)).Plate);
    }

    [Fact]
    public async Task Create_WithMissingData_ReturnsSpanishFieldErrors()
    {
        var response = await SendAsync(superadmin, HttpMethod.Post, "/api/vehicles", companyA.Id, new { });

        var errors = await ErrorsAsync(response);
        Assert.Equal(["plate", "vehicleModelId"], errors.Keys.Order());
    }

    [Fact]
    public async Task Create_WithAnUnknownModel_ReturnsAnError()
    {
        var response = await SendAsync(superadmin, HttpMethod.Post, "/api/vehicles", companyA.Id, new { plate = "ABC-123", vehicleModelId = Guid.NewGuid() });

        Assert.Contains("vehicleModelId", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Create_DuplicatePlateInTheSameCompany_ReturnsConflict()
    {
        (await CreateAsync(companyA.Id, "ABC-123")).EnsureSuccessStatusCode();

        var response = await CreateAsync(companyA.Id, "abc-123");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(VehicleService.DuplicatePlateMessage, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Create_SamePlateInAnotherCompany_IsAllowed()
    {
        (await CreateAsync(companyA.Id, "ABC-123")).EnsureSuccessStatusCode();

        var response = await CreateAsync(companyB.Id, "ABC-123");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Get_FromAnotherCompany_ReturnsNotFound_AndListIsIsolated()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var foreign = await SendAsync(superadmin, HttpMethod.Get, $"/api/vehicles/{vehicle.Id}", companyB.Id);
        var listB = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles", companyB.Id));
        var listA = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles", companyA.Id));

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(listB.Items);
        Assert.Equal(vehicle.Id, Assert.Single(listA.Items).Id);
    }

    [Fact]
    public async Task Update_ChangesTankAndPerformance_AndMarksTheAdjustedSources()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var adjusted = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyA.Id, new { tankLiters = 55m, combinedKmPerLiter = 12.5m });
        var restored = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyA.Id, new { tankLiters = 41m, combinedKmPerLiter = 15m });

        Assert.Equal(HttpStatusCode.OK, adjusted.StatusCode);
        var changed = await ReadAsync<VehicleResponse>(adjusted);
        Assert.Equal((55m, 12.5m), (changed.TankLiters, changed.CombinedKmPerLiter));
        Assert.Equal((VehicleValueSource.Adjusted, VehicleValueSource.Adjusted), (changed.TankSource, changed.PerformanceSource));

        var back = await ReadAsync<VehicleResponse>(restored);
        Assert.Equal((VehicleValueSource.Catalog, VehicleValueSource.Catalog), (back.TankSource, back.PerformanceSource));
    }

    [Fact]
    public async Task Update_StoresTheKmPerDayOfTheVehicle()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/vehicles/{vehicle.Id}",
            companyA.Id,
            new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay = 180m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var changed = await ReadAsync<VehicleResponse>(response);
        Assert.Equal(180m, changed.KmPerDay);
        Assert.Equal(180m, changed.EffectiveKmPerDay);
        Assert.Equal(VehicleKmPerDaySource.Vehicle, changed.KmPerDaySource);
    }

    [Fact]
    public async Task Update_WithoutKmPerDay_FallsBackToTheCompanyDefault()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));
        (await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/vehicles/{vehicle.Id}",
            companyA.Id,
            new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay = 180m })).EnsureSuccessStatusCode();

        var response = await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/vehicles/{vehicle.Id}",
            companyA.Id,
            new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay = (decimal?)null });

        var cleared = await ReadAsync<VehicleResponse>(response);
        Assert.Null(cleared.KmPerDay);
        Assert.Equal(120m, cleared.EffectiveKmPerDay);
        Assert.Equal(VehicleKmPerDaySource.CompanyDefault, cleared.KmPerDaySource);
    }

    [Fact]
    public async Task Update_WithoutKmPerDay_UsesTheDefaultOfItsOwnCompany()
    {
        (await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/clients/{companyB.Id}/settings",
            null,
            new { performanceTolerancePercent = 20m, priceTolerancePercent = 5m, defaultKmPerDay = 90m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" })).EnsureSuccessStatusCode();

        var vehicleA = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "KM-A"));
        var vehicleB = await ReadAsync<VehicleResponse>(await CreateAsync(companyB.Id, "KM-B"));

        Assert.Equal(120m, vehicleA.EffectiveKmPerDay);
        Assert.Equal(90m, vehicleB.EffectiveKmPerDay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1_000_000)]
    public async Task Update_WithInvalidKmPerDay_ReturnsFieldError(int kmPerDay)
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/vehicles/{vehicle.Id}",
            companyA.Id,
            new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay });

        Assert.Contains("kmPerDay", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Update_OfAnotherCompany_ReturnsNotFound()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyB.Id, new { tankLiters = 55m, combinedKmPerLiter = 12.5m });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(0, 15, "tankLiters")]
    [InlineData(41, 0, "combinedKmPerLiter")]
    [InlineData(-5, -1, "combinedKmPerLiter")]
    public async Task Update_WithInvalidValues_ReturnsFieldErrors(int tank, decimal performance, string field)
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyA.Id, new { tankLiters = tank, combinedKmPerLiter = performance });

        Assert.Contains(field, (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task List_SearchesByPlateBrandOrModel()
    {
        await CreateAsync(companyA.Id, "ABC-123");
        await CreateAsync(companyA.Id, "XYZ-987");

        var byPlate = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles?search=xyz", companyA.Id));
        var byModel = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles?search=versa", companyA.Id));
        var none = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles?search=ford", companyA.Id));

        Assert.Equal("XYZ-987", Assert.Single(byPlate.Items).Plate);
        Assert.Equal(2, byModel.Items.Count);
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task Requests_WithoutTheCompanyHeader_ReturnForbidden()
    {
        var response = await superadmin.GetAsync("/api/vehicles");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Selecciona una empresa", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Requests_WithAMalformedOrUnknownCompany_ReturnTheExpectedProblem()
    {
        var malformed = new HttpRequestMessage(HttpMethod.Get, "/api/vehicles");
        malformed.Headers.Add(CurrentCompany.HeaderName, "not-a-guid");
        var malformedResponse = await superadmin.SendAsync(malformed);

        var unknown = await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles", Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, malformedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Dispatcher_OnlySeesTheLinkedCompany_IgnoringTheHeader()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "DISP-A1"));
        await CreateAsync(companyB.Id, "DISP-B1");
        (await superadmin.PostAsJsonAsync(
            $"/api/clients/{companyA.Id}/users",
            new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" })).EnsureSuccessStatusCode();

        using var dispatcher = factory.CreateDispatcherClient("kc-ana@empresa-a.mx");
        var page = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(dispatcher, HttpMethod.Get, "/api/vehicles", companyB.Id));

        Assert.Equal(vehicle.Id, Assert.Single(page.Items).Id);
    }

    [Fact]
    public async Task Update_OfADeactivatedVehicle_ReturnsBadRequest()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));
        (await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = false })).EnsureSuccessStatusCode();

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyA.Id,
            new { tankLiters = 50m, combinedKmPerLiter = 12m, kmPerDay = 100m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_DeactivatesAndReactivatesTheVehicle()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var deactivated = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.False((await ReadAsync<VehicleResponse>(deactivated)).Active);

        var list = await ReadAsync<PagedResponse<VehicleResponse>>(await SendAsync(superadmin, HttpMethod.Get, "/api/vehicles", companyA.Id));
        Assert.False(Assert.Single(list.Items).Active);

        var reactivated = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = true });
        Assert.True((await ReadAsync<VehicleResponse>(reactivated)).Active);
    }

    [Fact]
    public async Task SetStatus_OfAnotherCompany_ReturnsNotFound()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyB.Id, new { active = false });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_WithoutTheActiveFlag_ReturnsFieldError()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "ABC-123"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { });

        Assert.Contains("active", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Specs_ReturnsTheEffectiveValuesOfTheCompanyVehicle()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "SPEC-01"));
        (await SendAsync(superadmin, HttpMethod.Put, $"/api/vehicles/{vehicle.Id}", companyA.Id, new { tankLiters = 55m, combinedKmPerLiter = 12.5m }))
            .EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var specsService = scope.ServiceProvider.GetRequiredService<VehicleSpecsService>();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyA.Id);
        var specs = await specsService.GetAsync(vehicle.Id, CancellationToken.None);

        Assert.NotNull(specs);
        Assert.Equal((55m, 12.5m, 120m, true), (specs.TankLiters, specs.CombinedKmPerLiter, specs.KmPerDay, specs.Active));
        Assert.Equal((VehicleValueSource.Adjusted, VehicleValueSource.Adjusted), (specs.TankSource, specs.PerformanceSource));
        Assert.Equal(VehicleKmPerDaySource.CompanyDefault, specs.KmPerDaySource);
    }

    [Fact]
    public async Task Specs_UsesTheKmPerDayOfTheVehicleWhenSet()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "SPEC-03"));
        (await SendAsync(
            superadmin,
            HttpMethod.Put,
            $"/api/vehicles/{vehicle.Id}",
            companyA.Id,
            new { tankLiters = 41m, combinedKmPerLiter = 15m, kmPerDay = 150m })).EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyA.Id);
        var specs = await scope.ServiceProvider.GetRequiredService<VehicleSpecsService>().GetAsync(vehicle.Id, CancellationToken.None);

        Assert.NotNull(specs);
        Assert.Equal(150m, specs.KmPerDay);
        Assert.Equal(VehicleKmPerDaySource.Vehicle, specs.KmPerDaySource);
    }

    [Fact]
    public async Task Specs_HidesVehiclesOfAnotherCompany()
    {
        var vehicle = await ReadAsync<VehicleResponse>(await CreateAsync(companyA.Id, "SPEC-02"));

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyB.Id);
        var specs = await scope.ServiceProvider.GetRequiredService<VehicleSpecsService>().GetAsync(vehicle.Id, CancellationToken.None);

        Assert.Null(specs);
    }

    private Task<HttpResponseMessage> CreateAsync(Guid companyId, string plate) =>
        SendAsync(superadmin, HttpMethod.Post, "/api/vehicles", companyId, new { plate, vehicleModelId = model.Id });

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, Guid companyId, object? body = null) =>
        SendAsync(client, method, url, (Guid?)companyId, body);

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, Guid? companyId, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (companyId is { } id)
        {
            request.Headers.Add(CurrentCompany.HeaderName, id.ToString());
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        var response = await superadmin.PostAsJsonAsync("/api/clients", new { externalId });
        return await ReadAsync<ClientResponse>(response);
    }
}