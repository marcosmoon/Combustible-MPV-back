using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Drivers;

[Collection(IntegrationCollection.Name)]
public class DriversTests(ApiFactory factory) : IAsyncLifetime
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
        factory.CorporateDirectory.Users["empresa-a"] =
        [
            new CorporateUser("user-ana", "Ana", "ana@a.mx"),
            new CorporateUser("user-beto", "Beto", null),
        ];
        factory.CorporateDirectory.Users["empresa-b"] = [new CorporateUser("user-carla", "Carla", null)];
        factory.CorporateDirectory.Cards["empresa-a"] = [new CorporateCard("user-ana", "QR0001")];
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
    public async Task Available_ListsCompanyUsersThatAreNotDriversYet()
    {
        await CreateAsync(companyA.Id, "user-ana");

        var available = await ReadAsync<List<AvailableDriverResponse>>(await SendAsync(HttpMethod.Get, "/api/drivers/available", companyA.Id));

        Assert.Equal(["user-beto"], available.Select(u => u.CorporateUserId));
    }

    [Fact]
    public async Task Create_MarksTheCorporateUserAsDriver_WithCardFromTheCorporate()
    {
        var response = await CreateAsync(companyA.Id, "user-ana");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var driver = await ReadAsync<DriverResponse>(response);
        Assert.Equal(("Ana", "ana@a.mx", false, true), (driver.Name, driver.Email, driver.MissingCard, driver.MissingVehicle));
        Assert.Equal(["QR0001"], driver.CardNumbers);
        Assert.Equal($"/api/drivers/{driver.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_WithUserWithoutCard_FlagsMissingCard()
    {
        var driver = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-beto"));

        Assert.True(driver.MissingCard);
        Assert.Empty(driver.CardNumbers);
    }

    [Fact]
    public async Task Create_WithUserOfAnotherCompany_IsRejected()
    {
        var response = await CreateAsync(companyA.Id, "user-carla");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("corporateUserId", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Create_WithMissingUser_ReturnsFieldError()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/drivers", companyA.Id, new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_Twice_ReturnsConflict()
    {
        await CreateAsync(companyA.Id, "user-ana");

        Assert.Equal(HttpStatusCode.Conflict, (await CreateAsync(companyA.Id, "user-ana")).StatusCode);
    }

    [Fact]
    public async Task SetVehicle_AssignsAndClearsTheUsualVehicle()
    {
        var driver = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");

        var assigned = await ReadAsync<DriverResponse>(await SetVehicleAsync(companyA.Id, driver.Id, vehicle.Id));
        Assert.Equal((vehicle.Id, "ABC-123", false), (assigned.VehicleId, assigned.VehiclePlate, assigned.MissingVehicle));

        var cleared = await ReadAsync<DriverResponse>(await SetVehicleAsync(companyA.Id, driver.Id, null));
        Assert.Equal((null, true), (cleared.VehicleId, cleared.MissingVehicle));
    }

    [Fact]
    public async Task SetVehicle_WithVehicleOfAnotherCompany_IsRejected()
    {
        var driver = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        var otherVehicle = await CreateVehicleAsync(companyB.Id, "ZZZ-999");

        var response = await SetVehicleAsync(companyA.Id, driver.Id, otherVehicle.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("vehicleId", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SetVehicle_WithInactiveVehicle_IsRejected()
    {
        var driver = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        (await SendAsync(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = false }))
            .EnsureSuccessStatusCode();

        var response = await SetVehicleAsync(companyA.Id, driver.Id, vehicle.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("El vehículo está dado de baja.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OtherCompanyDriver_IsNotFound_AndNotListed()
    {
        var driver = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/drivers/{driver.Id}", companyB.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetVehicleAsync(companyB.Id, driver.Id, null)).StatusCode);
        Assert.Empty(await ReadAsync<List<DriverResponse>>(await SendAsync(HttpMethod.Get, "/api/drivers", companyB.Id)));
    }

    [Fact]
    public async Task Superadmin_WithoutCompany_IsForbidden()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, "/api/drivers", null)).StatusCode);
    }

    [Fact]
    public async Task List_WhenTheCorporateIsDown_Returns503()
    {
        factory.CorporateDirectory.Unavailable = true;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await SendAsync(HttpMethod.Get, "/api/drivers", companyA.Id)).StatusCode);
    }

    [Fact]
    public async Task List_FlagsDriversWhoAreNoLongerActiveInTheCorporate()
    {
        await CreateAsync(companyA.Id, "user-beto");
        factory.CorporateDirectory.Users["empresa-a"].RemoveAll(u => u.ExternalId == "user-beto");

        var drivers = await ReadAsync<List<DriverResponse>>(await SendAsync(HttpMethod.Get, "/api/drivers", companyA.Id));

        Assert.True(Assert.Single(drivers).InactiveInCorporate);
    }

    [Fact]
    public async Task ResolveByCard_WithCardAssignedToTwoDrivers_PicksTheOldest()
    {
        var ana = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        await CreateAsync(companyA.Id, "user-beto");
        factory.CorporateDirectory.Cards["empresa-a"].Add(new CorporateCard("user-beto", "QR0001"));

        Assert.Equal(ana.Id, (await ResolveAsync(companyA.Id, "QR0001")).DriverId);
    }

    [Fact]
    public async Task ResolveByCard_FollowsCardToDriverToUsualVehicle()
    {
        var ana = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        var noVehicle = await ResolveAsync(companyA.Id, "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await SetVehicleAsync(companyA.Id, ana.Id, vehicle.Id);

        var resolved = await ResolveAsync(companyA.Id, " QR0001 ");

        Assert.Equal(new DriverResolution(DriverResolutionStatus.NoVehicle, ana.Id), noVehicle);
        Assert.Equal(new DriverResolution(DriverResolutionStatus.Resolved, ana.Id, vehicle.Id), resolved);
    }

    [Fact]
    public async Task ResolveByCard_WithDeactivatedUsualVehicle_HasNoVehicle_AndRecoversWhenReactivated()
    {
        var ana = await ReadAsync<DriverResponse>(await CreateAsync(companyA.Id, "user-ana"));
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await SetVehicleAsync(companyA.Id, ana.Id, vehicle.Id);

        await SendAsync(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = false });
        var deactivated = await ResolveAsync(companyA.Id, "QR0001");
        await SendAsync(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = true });
        var reactivated = await ResolveAsync(companyA.Id, "QR0001");

        Assert.Equal(new DriverResolution(DriverResolutionStatus.NoVehicle, ana.Id), deactivated);
        Assert.Equal(new DriverResolution(DriverResolutionStatus.Resolved, ana.Id, vehicle.Id), reactivated);
    }

    [Fact]
    public async Task ResolveByCard_WithUnknownCardOrUserNotMarkedAsDriver_HasNoDriver()
    {
        factory.CorporateDirectory.Cards["empresa-a"].Add(new CorporateCard("user-beto", "QR0002"));

        Assert.Equal(DriverResolutionStatus.NoDriver, (await ResolveAsync(companyA.Id, "QR9999")).Status);
        Assert.Equal(DriverResolutionStatus.NoDriver, (await ResolveAsync(companyA.Id, "QR0002")).Status);
    }

    [Fact]
    public async Task ResolveByCard_DoesNotCrossCompanies()
    {
        await CreateAsync(companyA.Id, "user-ana");
        factory.CorporateDirectory.Cards["empresa-b"] = [new CorporateCard("user-ana", "QR0001")];

        Assert.Equal(DriverResolutionStatus.NoDriver, (await ResolveAsync(companyB.Id, "QR0001")).Status);
    }

    private Task<HttpResponseMessage> CreateAsync(Guid companyId, string corporateUserId) =>
        SendAsync(HttpMethod.Post, "/api/drivers", companyId, new { corporateUserId });

    private async Task<DriverResolution> ResolveAsync(Guid companyId, string cardNumber)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyId);
        return await scope.ServiceProvider.GetRequiredService<DriverLookup>()
            .ResolveByCardAsync(companyId, cardNumber, CancellationToken.None);
    }

    private Task<HttpResponseMessage> SetVehicleAsync(Guid companyId, Guid driverId, Guid? vehicleId) =>
        SendAsync(HttpMethod.Put, $"/api/drivers/{driverId}/vehicle", companyId, new { vehicleId });

    private async Task<VehicleResponse> CreateVehicleAsync(Guid companyId, string plate) =>
        await ReadAsync<VehicleResponse>(
            await SendAsync(HttpMethod.Post, "/api/vehicles", companyId, new { plate, vehicleModelId = model.Id }));

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Guid? companyId, object? body = null)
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

        return superadmin.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        return await ReadAsync<ClientResponse>(await superadmin.PostAsJsonAsync("/api/clients", new { externalId }));
    }
}