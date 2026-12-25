using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

[Collection(IntegrationCollection.Name)]
public partial class FuelLoadsTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly DateOnly Today = DateOnly.FromDateTime(MexicoTime.ToLocal(DateTimeOffset.UtcNow));

    private const string Midnight = "00:00";
    private static readonly LoadControl[] AllControls =
    [
        LoadControl.Identity,
        LoadControl.Gps,
        LoadControl.OdometerPhoto,
        LoadControl.AmountCap,
        LoadControl.TankCapacity,
        LoadControl.FuelPrice,
        LoadControl.ExpectedConsumption,
        LoadControl.OdometerConsistency,
        LoadControl.ActualYield,
        LoadControl.Splitting,
        LoadControl.Schedule,
        LoadControl.TicketDuplicate,
        LoadControl.TicketAmount,
        LoadControl.TicketDeadline,
    ];

    private static readonly LoadControl[] FlagControls = [LoadControl.Identity, LoadControl.Gps, LoadControl.OdometerPhoto];

    private static readonly LoadControl[] CardControls = [LoadControl.TankCapacity, LoadControl.FuelPrice, LoadControl.ExpectedConsumption];

    private const string Noon = "12:00";

    private HttpClient superadmin = null!;
    private ClientResponse companyA = null!;
    private ClientResponse companyB = null!;
    private FuelStationResponse station = null!;
    private VehicleModelResponse model = null!;
    private Guid stateId;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
        await UpdatePriceToleranceAsync(companyA.Id, 5m);
        await UpdatePriceToleranceAsync(companyB.Id, 5m);
        stateId = await QueryAsync(db => db.Set<State>().Where(s => s.CveEnt == "22").Select(s => s.Id).SingleAsync());
        station = await CreateStationAsync("ESTACION PRUEBA");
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
    public async Task Capture_WithoutRequiredFields_ReturnsAllFieldErrors()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal(
            ["fuelStationId", "liters", "loadDate", "loadTime", "odometer", "pricePerLiter", "vehicleId"],
            problem.Errors.Keys.Order());
    }

    [Fact]
    public async Task Capture_WithZeroAmountAndPrice_ReturnsFieldErrors()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = station.Id,
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 0m,
            pricePerLiter = 0m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Contains("amount", problem.Errors.Keys);
        Assert.Contains("pricePerLiter", problem.Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithFutureDate_ReturnsErrorOnLoadDate()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = station.Id,
            loadDate = Today.AddDays(1),
            loadTime = Midnight,
            odometer = 1000,
            amount = 500m,
            pricePerLiter = 25m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Contains("loadDate", problem.Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithUnknownStation_ReturnsErrorOnFuelStationId()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = Guid.NewGuid(),
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 500m,
            pricePerLiter = 25m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Contains("fuelStationId", problem.Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithValidData_SavesTheLoadAsCaptured()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "  QR0001 ",
            fuelStationId = station.Id,
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 500m,
            pricePerLiter = 25m,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<FuelLoadResponse>(response);
        Assert.Equal("QR0001", created.CardNumber);
        Assert.Equal(station.Id, created.FuelStationId);
        Assert.Equal("ESTACION PRUEBA", created.FuelStationName);
        Assert.Equal(500m, created.Amount);
        Assert.Equal(25m, created.PricePerLiter);
        Assert.Equal(20.00m, created.Liters);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(companyA.Id, saved.CompanyId);
    }

    [Fact]
    public async Task Capture_PersistsTheLitersAsAmountOverPrice()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(20.00m, created.Liters);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Equal(20.00m, saved.Liters);
    }

    [Fact]
    public async Task Capture_RoundsTheLitersToTwoDecimals()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 100m, 3m);

        Assert.Equal(33.33m, created.Liters);
    }

    [Fact]
    public async Task Capture_RoundsLitersMidpointsAwayFromZero()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 0.5m, 100m);

        Assert.Equal(0.01m, created.Liters);
    }

    [Fact]
    public async Task Capture_LaterLoadsAtAnotherPriceDoNotChangeStoredLiters()
    {
        var first = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 20m);

        var loads = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().ToListAsync());
        Assert.Equal(20.00m, loads.Single(l => l.Id == first.Id).Liters);
        Assert.Contains(loads, l => l.Liters == 25.00m);
    }

    [Fact]
    public async Task Capture_WithAnAmountTooSmallForZeroLiters_IsRejected()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = station.Id,
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 0.01m,
            pricePerLiter = 25m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Contains("amount", problem.Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithAnAmountAndPriceThatOverflowTheLiters_IsRejected()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = station.Id,
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 9_999_999_999.99m,
            pricePerLiter = 0.001m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Contains("amount", problem.Errors.Keys);
    }

    [Fact]
    public async Task Capture_RoundsTheAmountAndThePriceToTheirStoredPrecision()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500.005m, 25.0005m);

        Assert.Equal(500.01m, created.Amount);
        Assert.Equal(25.001m, created.PricePerLiter);
    }

    [Fact]
    public async Task Capture_IsIsolatedByCompany()
    {
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var fromCompanyB = await QueryForCompanyAsync(companyB.Id, db => db.Set<FuelLoad>().ToListAsync());
        var fromCompanyA = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().ToListAsync());

        Assert.Empty(fromCompanyB);
        Assert.Single(fromCompanyA);
    }

    [Fact]
    public async Task Capture_ResolvesTheDriverOwnerOfTheCardAndItsUsualVehicle()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var driver = await CreateDriverAsync(companyA.Id, "user-ana", vehicle.Id, "QR0001");

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(driver.Id, created.DriverId);
        Assert.Equal("Ana", created.DriverName);
        Assert.Equal(vehicle.Id, created.VehicleId);
        Assert.Equal("ABC-123", created.VehiclePlate);
        Assert.Equal(FuelLoadLink.Complete, created.LoadLink);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Equal(driver.Id, saved.DriverId);
        Assert.Equal(vehicle.Id, saved.VehicleId);
    }

    [Fact]
    public async Task Capture_WithCardThatHasNoDriver_SavesTheLoadWithoutDriverOrVehicle()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Null(created.DriverId);
        Assert.Null(created.DriverName);
        Assert.Null(created.VehicleId);
        Assert.Null(created.VehiclePlate);
        Assert.Equal(FuelLoadLink.WithoutDriver, created.LoadLink);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Null(saved.DriverId);
        Assert.Null(saved.VehicleId);
    }

    [Fact]
    public async Task Capture_WithDriverWithoutUsualVehicle_StoresTheDriverWithoutVehicle()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var driver = await CreateDriverAsync(companyA.Id, "user-ana", null, "QR0001");

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(driver.Id, created.DriverId);
        Assert.Equal("Ana", created.DriverName);
        Assert.Null(created.VehicleId);
        Assert.Null(created.VehiclePlate);
        Assert.Equal(FuelLoadLink.WithoutVehicle, created.LoadLink);
    }

    [Fact]
    public async Task Capture_KeepsTheResolvedDriverAndVehicle_WhenTheCardOrAssignmentChanges()
    {
        RegisterCorporateUser("user-ana", "QR0001", "QR0002");
        var originalVehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var driver = await CreateDriverAsync(companyA.Id, "user-ana", originalVehicle.Id, "QR0001");
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var otherVehicle = await CreateVehicleAsync(companyA.Id, "XYZ-789");
        (await SendAsync(
            HttpMethod.Put,
            $"/api/drivers/{driver.Id}/assignment",
            companyA.Id,
            new { vehicleId = otherVehicle.Id, cardNumber = "QR0002" })).EnsureSuccessStatusCode();

        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Equal("QR0001", saved.CardNumber);
        Assert.Equal(driver.Id, saved.DriverId);
        Assert.Equal(originalVehicle.Id, saved.VehicleId);
    }

    [Fact]
    public async Task Capture_DoesNotResolveADriverOfAnotherCompany()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await CreateDriverAsync(companyA.Id, "user-ana", vehicle.Id, "QR0001");
        factory.CorporateDirectory.Users["empresa-b"] = [new CorporateUser("user-beto", "Beto", null)];
        factory.CorporateDirectory.Cards["empresa-b"] = [new CorporateCard("user-beto", "QR0002")];
        var vehicleB = await CreateVehicleAsync(companyB.Id, "BBB-222");
        var beto = await CreateDriverAsync(companyB.Id, "user-beto", vehicleB.Id, "QR0002");

        var withCardOfA = await CaptureInCompanyBAsync("QR0001");
        var withOwnCard = await CaptureInCompanyBAsync("QR0002");

        Assert.Null(withCardOfA.DriverId);
        Assert.Null(withCardOfA.VehicleId);
        Assert.Equal((beto.Id, vehicleB.Id), (withOwnCard.DriverId, withOwnCard.VehicleId));
    }

    [Fact]
    public async Task Capture_WhenTheCorporateDirectoryIsDown_Returns503AndSavesNothing()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await CreateDriverAsync(companyA.Id, "user-ana", vehicle.Id, "QR0001");
        factory.CorporateDirectory.Unavailable = true;

        var response = await SendAsync(HttpMethod.Post, "/api/fuel-loads", companyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = station.Id,
            loadDate = Today,
            loadTime = Midnight,
            odometer = 1000,
            amount = 500m,
            pricePerLiter = 25m,
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().ToListAsync()));
    }

    [Fact]
    public async Task List_WithoutLoads_ReturnsAnEmptyPage()
    {
        var page = await ListAsync(companyA.Id, "");

        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
    }

    [Fact]
    public async Task List_ReturnsTheLoadsNewestDateFirstThenNewestCaptured()
    {
        var oldest = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 500m, 25m);
        var newest = await CreateLoadAsync("QR0002", station.Id, Today, 600m, 25m);
        var sameDayFirst = await CreateLoadAsync("QR0003", station.Id, Today.AddDays(-2), 700m, 25m);
        var sameDayLast = await CreateLoadAsync("QR0004", station.Id, Today.AddDays(-2), 800m, 25m);

        var page = await ListAsync(companyA.Id, "");

        Assert.Equal([newest.Id, sameDayLast.Id, sameDayFirst.Id, oldest.Id], page.Items.Select(l => l.Id));
        Assert.Equal(4, page.Total);
        Assert.Equal(station.Name, page.Items[0].FuelStationName);
        Assert.Equal(24m, page.Items[0].Liters);
    }

    [Fact]
    public async Task List_FiltersByVehicle()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await CreateDriverAsync(companyA.Id, "user-ana", vehicle.Id, "QR0001");
        var ofVehicle = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);
        await CreateLoadAsync("QR0009", station.Id, Today, 500m, 25m);

        var page = await ListAsync(companyA.Id, $"?vehicleId={vehicle.Id}");

        var row = Assert.Single(page.Items);
        Assert.Equal(ofVehicle.Id, row.Id);
        Assert.Equal("ABC-123", row.VehiclePlate);
        Assert.Equal("Ana", row.DriverName);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_WithAVehicleOfAnotherCompany_ReturnsNotFound()
    {
        var vehicleOfB = await CreateVehicleAsync(companyB.Id, "BBB-222");

        var response = await SendAsync(HttpMethod.Get, $"/api/fuel-loads?vehicleId={vehicleOfB.Id}", companyA.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task List_WithAnUnknownVehicle_ReturnsNotFound()
    {
        var response = await SendAsync(HttpMethod.Get, $"/api/fuel-loads?vehicleId={Guid.NewGuid()}", companyA.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task List_Paginates()
    {
        for (var day = 0; day < 5; day++)
        {
            await CreateLoadAsync($"QR000{day}", station.Id, Today.AddDays(-day), 500m, 25m);
        }

        var second = await ListAsync(companyA.Id, "?page=2&pageSize=2");
        var clamped = await ListAsync(companyA.Id, "?page=0&pageSize=1000");

        Assert.Equal(2, second.Items.Count);
        Assert.Equal(2, second.Page);
        Assert.Equal(2, second.PageSize);
        Assert.Equal(5, second.Total);
        Assert.Equal(Today.AddDays(-2), second.Items[0].LoadDate);
        Assert.Equal(1, clamped.Page);
        Assert.Equal(100, clamped.PageSize);
        Assert.Equal(5, clamped.Items.Count);
    }

    [Fact]
    public async Task List_IsIsolatedByCompany()
    {
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);
        var ofB = await CaptureInCompanyBAsync("QR0002");

        var listB = await ListAsync(companyB.Id, "");
        var listA = await ListAsync(companyA.Id, "");

        Assert.Equal([ofB.Id], listB.Items.Select(l => l.Id));
        Assert.Single(listA.Items);
        Assert.NotEqual(ofB.Id, listA.Items[0].Id);
    }

    [Fact]
    public async Task List_ShowsLoadsWithoutDriverOrVehicleWithNulls()
    {
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var row = Assert.Single((await ListAsync(companyA.Id, "")).Items);

        Assert.Null(row.DriverId);
        Assert.Null(row.DriverName);
        Assert.Null(row.VehicleId);
        Assert.Null(row.VehiclePlate);
    }

    [Fact]
    public async Task List_ReturnsTheSameLoadLinkAsCaptureForEachRow()
    {
        factory.CorporateDirectory.Users["empresa-a"] =
        [
            new CorporateUser("user-ana", "Ana", null),
            new CorporateUser("user-beto", "Beto", null),
        ];
        factory.CorporateDirectory.Cards["empresa-a"] =
        [
            new CorporateCard("user-ana", "QR0002"),
            new CorporateCard("user-beto", "QR0003"),
        ];
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await CreateDriverAsync(companyA.Id, "user-ana", null, "QR0002");
        await CreateDriverAsync(companyA.Id, "user-beto", vehicle.Id, "QR0003");
        var withoutDriver = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);
        var withoutVehicle = await CreateLoadAsync("QR0002", station.Id, Today, 500m, 25m);
        var complete = await CreateLoadAsync("QR0003", station.Id, Today, 500m, 25m);

        var items = (await ListAsync(companyA.Id, "")).Items.ToDictionary(r => r.Id);

        Assert.Equal(FuelLoadLink.WithoutDriver, withoutDriver.LoadLink);
        Assert.Equal(FuelLoadLink.WithoutVehicle, withoutVehicle.LoadLink);
        Assert.Equal(FuelLoadLink.Complete, complete.LoadLink);
        Assert.Equal(withoutDriver.LoadLink, items[withoutDriver.Id].LoadLink);
        Assert.Equal(withoutVehicle.LoadLink, items[withoutVehicle.Id].LoadLink);
        Assert.Equal(complete.LoadLink, items[complete.Id].LoadLink);
    }

    [Fact]
    public async Task Capture_CreatesExactlySevenChecksInTheDatabaseAndTheResponse()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.Equal(14, saved.Count);
        Assert.All(saved, c => Assert.Equal(created.Id, c.FuelLoadId));
        Assert.Equal(AllControls, created.Checks.Select(c => c.Control));
    }

    [Fact]
    public async Task Capture_WithoutDriver_LeavesEveryControlNotEvaluatedWithItsReason()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
        Assert.All(created.Checks.Where(c => !FlagControls.Contains(c.Control)), c => Assert.Equal(LoadCheckResult.NotEvaluated, c.Result));
        Assert.All(created.Checks.Where(c => FlagControls.Contains(c.Control)), c => Assert.Equal(LoadCheckResult.Passed, c.Result));
        Assert.All(
            created.Checks.Where(c => CardControls.Contains(c.Control)),
            c => Assert.Equal("La tarjeta no pertenece a ningún conductor.", c.Reason));
        Assert.All(
            created.Checks.Where(c => !CardControls.Contains(c.Control) && !FlagControls.Contains(c.Control) && !LoadCheckRules.TicketControls.Contains(c.Control)),
            c => Assert.Equal("La carga no tiene vehículo.", c.Reason));
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.All(saved.Where(c => !FlagControls.Contains(c.Control)), c => Assert.Equal(LoadCheckResult.NotEvaluated, c.Result));
    }

    [Fact]
    public async Task Capture_WithoutVehicle_LeavesEveryControlNotEvaluatedWithItsReason()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        await CreateDriverAsync(companyA.Id, "user-ana", null, "QR0001");

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
        Assert.All(
            created.Checks.Where(c => CardControls.Contains(c.Control)),
            c => Assert.Equal("El conductor no tiene vehículo habitual.", c.Reason));
        Assert.All(
            created.Checks.Where(c => !CardControls.Contains(c.Control) && !FlagControls.Contains(c.Control) && !LoadCheckRules.TicketControls.Contains(c.Control)),
            c => Assert.Equal("La carga no tiene vehículo.", c.Reason));
    }

    [Fact]
    public async Task Capture_WithDriverAndVehicle_FirstLoadHasControlThreeNotEvaluatedForLackOfAPreviousLoad()
    {
        await SetUpDriverWithVehicleAsync();

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(created, LoadControl.TankCapacity).Result);
        Assert.Equal("No hay precio de referencia para la estación ni para su zona.", ControlOf(created, LoadControl.FuelPrice).Reason);
        Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", ControlOf(created, LoadControl.ExpectedConsumption).Reason);
    }

    [Fact]
    public async Task Capture_WithPriceTenPercentOverTheStationReference_RaisesAMediumAlertWithTheStationAsReference()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        Assert.Equal(LoadCheckResult.Alert, created.Evaluation);
        var price = ControlOf(created, LoadControl.FuelPrice);
        Assert.Equal(LoadControl.FuelPrice, price.Control);
        Assert.Equal(LoadCheckResult.Alert, price.Result);
        Assert.Equal(LoadCheckSeverity.Medium, price.Severity);
        Assert.Equal("precio por litro > referencia × (1 + tolerancia)", price.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Precio del ticket", 22m, "MXN/L", LoadCheckValueOrigin.Ticket),
                new LoadCheckValue("Precio de referencia", 20m, "MXN/L", LoadCheckValueOrigin.Station),
                new LoadCheckValue("Tolerancia de precio", 5m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Límite", 21m, "MXN/L", LoadCheckValueOrigin.Calculated),
            ],
            price.Values);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.Equal(price.Values, saved.Single(c => c.Control == LoadControl.FuelPrice).Values);
    }

    [Fact]
    public async Task Capture_WithPriceEqualToTheLimit_PassesControlTwo()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 420m, 21m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(created, LoadControl.FuelPrice).Result);
        Assert.Null(ControlOf(created, LoadControl.FuelPrice).Severity);
    }

    [Fact]
    public async Task Capture_WithoutStationPrice_FallsBackToTheZoneReference()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedZonePriceAsync(20m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        var price = ControlOf(created, LoadControl.FuelPrice);
        Assert.Equal(LoadCheckResult.Alert, price.Result);
        Assert.Equal(LoadCheckSeverity.Medium, price.Severity);
        Assert.Equal(new LoadCheckValue("Precio de referencia", 20m, "MXN/L", LoadCheckValueOrigin.Zone), price.Values[1]);
    }

    [Fact]
    public async Task Capture_WithoutAnyReference_LeavesControlTwoNotEvaluatedWithItsReason()
    {
        await SetUpDriverWithVehicleAsync();

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        var price = ControlOf(created, LoadControl.FuelPrice);
        Assert.Equal(LoadCheckResult.NotEvaluated, price.Result);
        Assert.Equal("No hay precio de referencia para la estación ni para su zona.", price.Reason);
        Assert.Empty(price.Values);
        Assert.Null(price.Formula);
    }

    [Fact]
    public async Task Capture_UsesTheReferenceOfTheLoadDateNotTheLatestOne()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m, Today.AddDays(-3));
        await SeedStationPriceAsync(station.Id, 30m, Today.AddDays(-1));

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-2), 440m, 22m);

        Assert.Equal(LoadCheckResult.Alert, ControlOf(created, LoadControl.FuelPrice).Result);
        Assert.Equal(20m, ControlOf(created, LoadControl.FuelPrice).Values[1].Value);
    }

    [Fact]
    public async Task Capture_UsesTheToleranceOfTheClient()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);
        await UpdatePriceToleranceAsync(companyA.Id, 20m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        Assert.Equal(LoadCheckResult.Passed, ControlOf(created, LoadControl.FuelPrice).Result);
        Assert.Equal(new LoadCheckValue("Tolerancia de precio", 20m, "%", LoadCheckValueOrigin.ClientSettings), ControlOf(created, LoadControl.FuelPrice).Values[2]);
        Assert.Equal(24m, ControlOf(created, LoadControl.FuelPrice).Values[3].Value);
    }

    [Fact]
    public async Task Capture_ChangingTheToleranceOrTheCnePriceLaterDoesNotChangeEarlierLoads()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        await UpdatePriceToleranceAsync(companyA.Id, 50m);
        await SeedStationPriceAsync(station.Id, 40m, Today, hour: 9);

        var listed = Assert.Single((await ListAsync(companyA.Id, "")).Items);
        Assert.Equal(LoadCheckResult.Alert, listed.Evaluation);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(listed, LoadControl.FuelPrice).Result);
        Assert.Equal(ControlOf(created, LoadControl.FuelPrice).Values, ControlOf(listed, LoadControl.FuelPrice).Values);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.Equal(ControlOf(created, LoadControl.FuelPrice).Values, saved.Single(c => c.Control == LoadControl.FuelPrice).Values);
    }

    [Fact]
    public async Task Capture_PriceAlertOfOneCompanyIsNotVisibleToTheOther()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);
        await CreateLoadAsync("QR0001", station.Id, Today, 440m, 22m);

        var fromCompanyB = await CaptureInCompanyBAsync("QR0001");

        Assert.All(
            fromCompanyB.Checks.Where(c => CardControls.Contains(c.Control)),
            c => Assert.Equal("La tarjeta no pertenece a ningún conductor.", c.Reason));
        Assert.Empty(await QueryForCompanyAsync(companyB.Id, db => db.Set<LoadCheck>().Where(c => c.Result == LoadCheckResult.Alert).ToListAsync()));
        Assert.DoesNotContain((await ListAsync(companyB.Id, "?onlyAlerts=true")).Items, l => l.Evaluation == LoadCheckResult.Alert);
    }

    [Fact]
    public async Task Capture_WithMoreLitersThanTheTank_RaisesACriticalAlertWithValuesAndCatalogOrigin()
    {
        await SetUpDriverWithVehicleAsync();

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);

        Assert.Equal(80m, created.Liters);
        Assert.Equal(LoadCheckResult.Alert, created.Evaluation);
        var tank = ControlOf(created, LoadControl.TankCapacity);
        Assert.Equal(LoadControl.TankCapacity, tank.Control);
        Assert.Equal(LoadCheckResult.Alert, tank.Result);
        Assert.Equal(LoadCheckSeverity.Critical, tank.Severity);
        Assert.Equal("litros > capacidad del tanque", tank.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Litros cargados", 80m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Capacidad del tanque", 41m, "L", LoadCheckValueOrigin.Catalog),
            ],
            tank.Values);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        var savedTank = saved.Single(c => c.Control == LoadControl.TankCapacity);
        Assert.Equal(LoadCheckResult.Alert, savedTank.Result);
        Assert.Equal(tank.Values, savedTank.Values);
        var listed = Assert.Single((await ListAsync(companyA.Id, "")).Items);
        Assert.Equal(LoadCheckResult.Alert, listed.Evaluation);
        Assert.Equal(tank.Values, ControlOf(listed, LoadControl.TankCapacity).Values);
        Assert.Equal(tank.Formula, ControlOf(listed, LoadControl.TankCapacity).Formula);
    }

    [Fact]
    public async Task Capture_WithLitersWithinTheTank_PassesControlOneButTheLoadStaysNotEvaluated()
    {
        await SetUpDriverWithVehicleAsync();

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 1025m, 25m);

        Assert.Equal(41m, created.Liters);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(created, LoadControl.TankCapacity).Result);
        Assert.Null(ControlOf(created, LoadControl.TankCapacity).Severity);
        Assert.Equal(2, ControlOf(created, LoadControl.TankCapacity).Values.Count);
        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
    }

    [Fact]
    public async Task Capture_UsesTheAdjustedTankAndReportsItsOrigin()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await AdjustTankAsync(vehicle.Id, 60m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today, 1250m, 25m);

        Assert.Equal(50m, created.Liters);
        var tank = ControlOf(created, LoadControl.TankCapacity);
        Assert.Equal(LoadCheckResult.Passed, tank.Result);
        Assert.Equal(new LoadCheckValue("Capacidad del tanque", 60m, "L", LoadCheckValueOrigin.Adjusted), tank.Values[1]);
    }

    [Fact]
    public async Task Capture_ChangingTheTankLaterDoesNotChangeEarlierLoads()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);

        await AdjustTankAsync(vehicle.Id, 100m);

        var listed = Assert.Single((await ListAsync(companyA.Id, "")).Items);
        Assert.Equal(LoadCheckResult.Alert, listed.Evaluation);
        Assert.Equal(ControlOf(created, LoadControl.TankCapacity).Values, ControlOf(listed, LoadControl.TankCapacity).Values);
        Assert.Equal(41m, ControlOf(listed, LoadControl.TankCapacity).Values[1].Value);
        Assert.Equal(LoadCheckValueOrigin.Catalog, ControlOf(listed, LoadControl.TankCapacity).Values[1].Origin);
    }

    [Fact]
    public async Task Capture_WithoutDriverOrVehicle_LeavesValuesAndFormulaEmpty()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);

        Assert.All(created.Checks.Where(c => !FlagControls.Contains(c.Control)), c =>
        {
            Assert.Null(c.Formula);
            Assert.Empty(c.Values);
        });
    }

    [Fact]
    public async Task List_WithOnlyAlerts_ReturnsJustTheLoadsWithAnAlertAndCountsThem()
    {
        await SetUpDriverWithVehicleAsync();
        var alert = await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 500m, 25m);
        await CreateLoadAsync("QR0009", station.Id, Today, 2000m, 25m);

        var all = await ListAsync(companyA.Id, "");
        var onlyAlerts = await ListAsync(companyA.Id, "?onlyAlerts=true");
        var notFiltered = await ListAsync(companyA.Id, "?onlyAlerts=false");

        Assert.Equal(3, all.Total);
        Assert.Equal(3, notFiltered.Total);
        var row = Assert.Single(onlyAlerts.Items);
        Assert.Equal(alert.Id, row.Id);
        Assert.Equal(1, onlyAlerts.Total);
    }

    [Fact]
    public async Task List_WithOnlyAlerts_CombinesWithTheVehicleFilterAndPaging()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-1), 2000m, 25m);

        var page = await ListAsync(companyA.Id, $"?vehicleId={vehicle.Id}&onlyAlerts=true&page=2&pageSize=1");

        Assert.Equal(2, page.Total);
        Assert.Equal(Today.AddDays(-1), Assert.Single(page.Items).LoadDate);
    }

    [Fact]
    public async Task List_WithOnlyAlerts_IsIsolatedByCompany()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today, 2000m, 25m);

        var ofB = await ListAsync(companyB.Id, "?onlyAlerts=true");

        Assert.Empty(ofB.Items);
        Assert.Equal(0, ofB.Total);
    }

    [Fact]
    public async Task List_ReturnsTheEvaluationAndTheChecksOfEachRow()
    {
        var created = await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var row = Assert.Single((await ListAsync(companyA.Id, "")).Items);

        Assert.Equal(created.Evaluation, row.Evaluation);
        Assert.Equal(LoadCheckResult.NotEvaluated, row.Evaluation);
        Assert.Equal(AllControls, row.Checks.Select(c => c.Control));
        Assert.All(row.Checks.Where(c => !FlagControls.Contains(c.Control)), c => Assert.False(string.IsNullOrWhiteSpace(c.Reason)));
    }

    [Fact]
    public async Task LoadChecks_AreIsolatedByCompany()
    {
        await CreateLoadAsync("QR0001", station.Id, Today, 500m, 25m);

        var fromCompanyB = await QueryForCompanyAsync(companyB.Id, db => db.Set<LoadCheck>().ToListAsync());
        var fromCompanyA = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());

        Assert.Empty(fromCompanyB);
        Assert.Equal(14, fromCompanyA.Count);
        Assert.Empty((await ListAsync(companyB.Id, "")).Items);
    }

    [Fact]
    public async Task ExpectedConsumption_FirstLoadOfAVehicle_IsNotEvaluatedBecauseThereIsNoPreviousLoad()
    {
        await SetUpDriverWithVehicleAsync();

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var control = ExpectedConsumptionOf(created);
        Assert.Equal(LoadCheckResult.NotEvaluated, control.Result);
        Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", control.Reason);
        Assert.Null(control.Severity);
        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().Where(c => c.Control == LoadControl.ExpectedConsumption).ToListAsync());
        Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", Assert.Single(saved).Reason);
    }

    [Fact]
    public async Task ExpectedConsumption_SecondLoadAboveTheLimit_RaisesAMediumAlertWithFormulaAndValues()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 500m, 25m);

        var control = ExpectedConsumptionOf(created);
        Assert.Equal(LoadCheckResult.Alert, control.Result);
        Assert.Equal(LoadCheckSeverity.Medium, control.Severity);
        Assert.Equal("litros del día > litros esperados × (1 + tolerancia)", control.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Litros cargados del día", 20m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Días desde la carga anterior", 2m, "días", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Km por día", 120m, "km/día", LoadCheckValueOrigin.CompanyDefault),
                new LoadCheckValue("Rendimiento", 15m, "km/L", LoadCheckValueOrigin.Catalog),
                new LoadCheckValue("Litros esperados", 16m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Tolerancia de rendimiento", 20m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Límite", 19.2m, "L", LoadCheckValueOrigin.Calculated),
            ],
            control.Values);
        Assert.Equal(LoadCheckResult.Alert, created.Evaluation);
        var listed = (await ListAsync(companyA.Id, "")).Items.Single(l => l.Id == created.Id);
        Assert.Equal(control.Values, ExpectedConsumptionOf(listed).Values);
    }

    [Fact]
    public async Task ExpectedConsumption_TwoLoadsOfARouteDay_UseTheRouteKmOnceAndNotTheKmPerDay()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);
        foreach (var (time, odometer) in new[] { ("08:00", 12000), ("14:00", 12300) })
        {
            var body = VehicleBody(vehicle.Id);
            body["loadTime"] = time;
            body["odometer"] = odometer;
            body["liters"] = 20m;
            body["routeKm"] = 600m;
            (await PostLoadAsync("/api/fuel-loads", companyA.Id, body)).EnsureSuccessStatusCode();
        }

        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().Where(c => c.Control == LoadControl.ExpectedConsumption).ToListAsync());

        // 600 km ÷ 15 km/L = 40 L expected for the day's 40 L; 120 km/day would have allowed 38.4 L.
        var ofTheDay = saved.Where(c => c.Values is not null).ToList();
        Assert.Equal(2, ofTheDay.Count);
        Assert.All(ofTheDay, c =>
        {
            Assert.Equal(LoadCheckResult.Passed, c.Result);
            Assert.Contains(new LoadCheckValue("Distancia de la ruta", 600m, "km", LoadCheckValueOrigin.Capture), c.Values!);
            Assert.Contains(new LoadCheckValue("Litros esperados", 40m, "L", LoadCheckValueOrigin.Calculated), c.Values!);
        });
    }

    [Fact]
    public async Task ExpectedConsumption_WithinToleranceOrEqualToTheLimit_Passes()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var within = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 400m, 25m);
        var atLimit = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-1), 480m, 25m);

        Assert.Equal(LoadCheckResult.Passed, ExpectedConsumptionOf(within).Result);
        Assert.Equal(19.2m, atLimit.Liters);
        Assert.Equal(LoadCheckResult.Passed, ExpectedConsumptionOf(atLimit).Result);
        Assert.Null(ExpectedConsumptionOf(atLimit).Severity);
    }

    [Fact]
    public async Task ExpectedConsumption_WithTheThreeControlsPassed_MakesTheEvaluationPassed()
    {
        await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 25m, Today.AddDays(-10));
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 400m, 25m);

        // The load has no ticket yet: the ticket controls are pending, every other control passed.
        Assert.All(created.Checks.Where(c => !LoadCheckRules.TicketControls.Contains(c.Control)), c => Assert.Equal(LoadCheckResult.Passed, c.Result));
        Assert.Equal(LoadCheckResult.NotEvaluated, created.Evaluation);
    }

    [Fact]
    public async Task ExpectedConsumption_UsesTheVehicleKmPerDayAndReportsItsOrigin()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await UpdateVehicleAsync(vehicle.Id, tankLiters: 41m, kmPerLiter: 15m, kmPerDay: 60m);
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 400m, 25m);

        var control = ExpectedConsumptionOf(created);
        Assert.Equal(LoadCheckResult.Alert, control.Result);
        Assert.Equal(new LoadCheckValue("Km por día", 60m, "km/día", LoadCheckValueOrigin.Vehicle), control.Values[2]);
        Assert.Equal(8m, control.Values[4].Value);
        Assert.Equal(9.6m, control.Values[6].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_ReportsAnAdjustedPerformance()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await UpdateVehicleAsync(vehicle.Id, tankLiters: 41m, kmPerLiter: 10m, kmPerDay: null);
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var created = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-4), 200m, 25m);

        var control = ExpectedConsumptionOf(created);
        Assert.Equal(new LoadCheckValue("Rendimiento", 10m, "km/L", LoadCheckValueOrigin.Adjusted), control.Values[3]);
        Assert.Equal(12m, control.Values[4].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_TwoLoadsOfTheSameDay_AreSummedAndBothShareTheResult()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);
        var first = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 250m, 25m);
        Assert.Equal(LoadCheckResult.Passed, ExpectedConsumptionOf(first).Result);

        var second = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 250m, 25m);

        var secondControl = ExpectedConsumptionOf(second);
        Assert.Equal(LoadCheckResult.Alert, secondControl.Result);
        Assert.Equal(20m, secondControl.Values[0].Value);
        var listed = (await ListAsync(companyA.Id, "")).Items.ToDictionary(l => l.Id);
        var firstNow = ExpectedConsumptionOf(listed[first.Id]);
        Assert.Equal(LoadCheckResult.Alert, firstNow.Result);
        Assert.Equal(LoadCheckSeverity.Medium, firstNow.Severity);
        Assert.Equal(secondControl.Values, firstNow.Values);
        Assert.Equal(secondControl.Formula, firstNow.Formula);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().Where(c => c.Control == LoadControl.ExpectedConsumption).ToListAsync());
        Assert.Equal(3, saved.Count);
    }

    [Fact]
    public async Task ExpectedConsumption_TwoLoadsOfTheFirstDay_AreBothNotEvaluated()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var second = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var items = (await ListAsync(companyA.Id, "")).Items;
        Assert.All(items, l => Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", ExpectedConsumptionOf(l).Reason));
        Assert.Equal(2, items.Count);
        Assert.Contains(items, l => l.Id == second.Id);
    }

    [Fact]
    public async Task ExpectedConsumption_ALoadWithAnEarlierDate_ReevaluatesTheFollowingGroup()
    {
        await SetUpDriverWithVehicleAsync();
        var first = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-10), 200m, 25m);
        var later = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-4), 1025m, 25m);
        Assert.Equal(LoadCheckResult.Passed, ExpectedConsumptionOf(later).Result);

        var middle = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-8), 500m, 25m);

        Assert.Equal(LoadCheckResult.Alert, ExpectedConsumptionOf(middle).Result);
        var listed = (await ListAsync(companyA.Id, "")).Items.ToDictionary(l => l.Id);
        var laterNow = ExpectedConsumptionOf(listed[later.Id]);
        Assert.Equal(LoadCheckResult.Alert, laterNow.Result);
        Assert.Equal(4m, laterNow.Values[1].Value);
        Assert.Equal(38.4m, laterNow.Values[6].Value);
        Assert.Equal(
            "Es la primera carga del vehículo, no hay carga anterior.",
            ExpectedConsumptionOf(listed[first.Id]).Reason);
    }

    [Fact]
    public async Task ExpectedConsumption_ALoadBeforeEveryOtherLoad_TurnsTheFormerFirstLoadIntoAnEvaluatedOne()
    {
        await SetUpDriverWithVehicleAsync();
        var formerFirst = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-4), 200m, 25m);
        Assert.Equal(LoadCheckResult.NotEvaluated, ExpectedConsumptionOf(formerFirst).Result);

        var older = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-6), 200m, 25m);

        Assert.Equal(LoadCheckResult.NotEvaluated, ExpectedConsumptionOf(older).Result);
        var listed = (await ListAsync(companyA.Id, "")).Items.ToDictionary(l => l.Id);
        var now = ExpectedConsumptionOf(listed[formerFirst.Id]);
        Assert.Equal(LoadCheckResult.Passed, now.Result);
        Assert.Equal(2m, now.Values[1].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_ChangingSettingsLater_DoesNotAlterLoadsOfOtherDays()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-10), 200m, 25m);
        var alerted = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-8), 500m, 25m);
        var passed = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-6), 250m, 25m);
        Assert.Equal(LoadCheckResult.Alert, ExpectedConsumptionOf(alerted).Result);
        Assert.Equal(LoadCheckResult.Passed, ExpectedConsumptionOf(passed).Result);

        await UpdatePerformanceToleranceAsync(companyA.Id, 100m);
        await UpdateVehicleAsync(vehicle.Id, tankLiters: 41m, kmPerLiter: 5m, kmPerDay: 10m);
        var newest = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-4), 200m, 25m);

        var listed = (await ListAsync(companyA.Id, "")).Items.ToDictionary(l => l.Id);
        Assert.Equal(ControlOf(alerted, LoadControl.ExpectedConsumption).Values, ExpectedConsumptionOf(listed[alerted.Id]).Values);
        Assert.Equal(LoadCheckResult.Alert, ExpectedConsumptionOf(listed[alerted.Id]).Result);
        Assert.Equal(ControlOf(passed, LoadControl.ExpectedConsumption).Values, ExpectedConsumptionOf(listed[passed.Id]).Values);
        Assert.Equal(100m, ExpectedConsumptionOf(newest).Values[5].Value);
        Assert.Equal(4m, ExpectedConsumptionOf(newest).Values[4].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_TheReevaluatedGroupKeepsTheVehicleDataOfItsCapture()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-10), 200m, 25m);
        var before = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-8), 400m, 25m);
        var following = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-6), 400m, 25m);
        Assert.Equal(15m, ExpectedConsumptionOf(following).Values[3].Value);

        await UpdateVehicleAsync(vehicle.Id, tankLiters: 41m, kmPerLiter: 12m, kmPerDay: null);
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-7), 100m, 25m);

        var listed = (await ListAsync(companyA.Id, "")).Items.ToDictionary(l => l.Id);
        Assert.Equal(ControlOf(before, LoadControl.ExpectedConsumption).Values, ExpectedConsumptionOf(listed[before.Id]).Values);
        var followingNow = ExpectedConsumptionOf(listed[following.Id]);
        Assert.Equal(ControlOf(following, LoadControl.ExpectedConsumption).Values![3].Value, followingNow.Values[3].Value);
        Assert.Equal(1m, followingNow.Values[1].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_CountsCalendarDaysAcrossMonthsAndYears()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, new DateOnly(2025, 12, 30), 200m, 25m);
        var acrossYear = await CreateLoadAsync("QR0001", station.Id, new DateOnly(2026, 1, 2), 200m, 25m);
        var acrossMonth = await CreateLoadAsync("QR0001", station.Id, new DateOnly(2026, 3, 1), 200m, 25m);

        Assert.Equal(3m, ExpectedConsumptionOf(acrossYear).Values[1].Value);
        Assert.Equal(58m, ExpectedConsumptionOf(acrossMonth).Values[1].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_LoadsWithoutDriverDoNotFormGroups()
    {
        await SetUpDriverWithVehicleAsync();
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);

        var orphan = await CreateLoadAsync("QR9999", station.Id, Today.AddDays(-3), 200m, 25m);

        Assert.Equal("La tarjeta no pertenece a ningún conductor.", ExpectedConsumptionOf(orphan).Reason);
        var next = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-2), 200m, 25m);
        Assert.Equal(3m, ExpectedConsumptionOf(next).Values[1].Value);
    }

    [Fact]
    public async Task ExpectedConsumption_IsIsolatedByCompany()
    {
        await SetUpDriverWithVehicleAsync();
        factory.CorporateDirectory.Users["empresa-b"] = [new CorporateUser("user-bea", "Bea", null)];
        factory.CorporateDirectory.Cards["empresa-b"] = [new CorporateCard("user-bea", "QR0002")];
        var vehicleB = await CreateVehicleAsync(companyB.Id, "XYZ-999");
        await CreateDriverAsync(companyB.Id, "user-bea", vehicleB.Id, "QR0002");
        await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-5), 200m, 25m);
        var loadA = await CreateLoadAsync("QR0001", station.Id, Today.AddDays(-3), 500m, 25m);

        var firstOfB = await ReadAsync<FuelLoadResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/fuel-loads",
            companyB.Id,
            new { cardNumber = "QR0002", fuelStationId = station.Id, loadDate = Today.AddDays(-3), loadTime = Midnight, odometer = 1000, amount = 500m, pricePerLiter = 25m }));

        Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", ExpectedConsumptionOf(firstOfB).Reason);
        Assert.Equal(LoadCheckResult.Alert, ExpectedConsumptionOf((await ListAsync(companyA.Id, "")).Items.Single(l => l.Id == loadA.Id)).Result);
        var itemsB = (await ListAsync(companyB.Id, "")).Items;
        Assert.Equal(firstOfB.Id, Assert.Single(itemsB).Id);
        Assert.Single((await QueryForCompanyAsync(companyB.Id, db => db.Set<LoadCheck>().Where(c => c.Control == LoadControl.ExpectedConsumption).ToListAsync())));
    }

    [Fact]
    public async Task Capture_ByVehicle_ResolvesTheUsualDriverAndComputesTheAmountFromLiters()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicle.Id));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<FuelLoadResponse>(response);
        Assert.Null(created.CardNumber);
        Assert.Equal(vehicle.Id, created.VehicleId);
        Assert.Equal("ABC-123", created.VehiclePlate);
        Assert.Equal("Ana", created.DriverName);
        Assert.Equal(FuelLoadLink.Complete, created.LoadLink);
        Assert.Equal(34m, created.Liters);
        Assert.Equal(868.36m, created.Amount);
        Assert.Equal(new TimeOnly(8, 30), created.LoadTime);
        Assert.Equal(12000, created.Odometer);
        Assert.Null(created.RouteKm);
        Assert.False(created.HasTicket);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Null(saved.CardNumber);
        Assert.Equal(created.DriverId, saved.DriverId);
    }

    [Fact]
    public async Task Capture_ByVehicleWithoutUsualDriver_SavesTheLoadWithoutDriver()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicle.Id)));

        Assert.Null(created.DriverId);
        Assert.Null(created.DriverName);
        Assert.Equal(vehicle.Id, created.VehicleId);
        Assert.Equal(FuelLoadLink.WithoutDriver, created.LoadLink);
    }

    [Fact]
    public async Task Capture_ByCard_KeepsResolvingTheDriverAndVehicle()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        var body = VehicleBody(vehicle.Id);
        body.Remove("vehicleId");
        body["cardNumber"] = " QR0001 ";

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal("QR0001", created.CardNumber);
        Assert.Equal(vehicle.Id, created.VehicleId);
        Assert.Equal("Ana", created.DriverName);
        Assert.Equal(FuelLoadLink.Complete, created.LoadLink);
    }

    [Fact]
    public async Task Capture_WithCardAndVehicle_ReturnsErrorOnVehicleId()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["cardNumber"] = "QR0001";

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal("Indica el vehículo o la tarjeta, no ambos.", Assert.Single(problem.Errors["vehicleId"]));
    }

    [Fact]
    public async Task Capture_WithLitersAndAmount_ReturnsErrorOnLiters()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["amount"] = 868.36m;

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal("Indica los litros o el importe, no ambos.", Assert.Single(problem.Errors["liters"]));
    }

    [Fact]
    public async Task Capture_ByVehicleWithAnAmount_ComputesTheLiters()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body.Remove("liters");
        body["amount"] = 868.36m;

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(34m, created.Liters);
        Assert.Equal(868.36m, created.Amount);
    }

    [Fact]
    public async Task Capture_WithLitersThatOverflowTheAmount_IsRejectedOnLiters()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["liters"] = 9_999_999m;
        body["pricePerLiter"] = 999_999m;

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("liters", (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Theory]
    [InlineData("odometer", 0)]
    [InlineData("odometer", -5)]
    [InlineData("odometer", 10_000_000)]
    [InlineData("routeKm", 0)]
    [InlineData("routeKm", 100_000)]
    [InlineData("liters", 0)]
    [InlineData("pricePerLiter", 0)]
    [InlineData("ticketAmount", 0)]
    public async Task Capture_WithAValueOutOfBounds_ReturnsErrorOnThatField(string field, int value)
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["ticketUuid"] = Guid.NewGuid().ToString();
        body[field] = value;

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Fact]
    public async Task Capture_AtTheBoundaryValues_IsAccepted()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["odometer"] = 9_999_999;
        body["routeKm"] = 99_999.99m;

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(9_999_999, created.Odometer);
        Assert.Equal(99_999.99m, created.RouteKm);
    }

    [Fact]
    public async Task Capture_WithAFutureDay_ReturnsErrorOnLoadDate()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["loadDate"] = Today.AddDays(1);

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("loadDate", (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Fact]
    public async Task Capture_TodayWithAFutureTime_ReturnsErrorOnLoadTime()
    {
        var nowLocal = MexicoTime.ToLocal(DateTimeOffset.UtcNow);
        if (nowLocal.Hour == 23 && nowLocal.Minute >= 57)
        {
            return; // No later time left today to send.
        }

        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["loadDate"] = DateOnly.FromDateTime(nowLocal);
        body["loadTime"] = "23:59";

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("loadTime", (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithATicket_NormalizesTheUuidAndDefaultsTheAmountToTheLoadAmount()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var uuid = Guid.NewGuid();
        var body = VehicleBody(vehicle.Id);
        body["ticketUuid"] = $" {uuid.ToString().ToLowerInvariant()} ";

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(uuid.ToString().ToUpperInvariant(), created.TicketUuid);
        Assert.Equal(868.36m, created.TicketAmount);
        Assert.True(created.HasTicket);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.Equal(created.TicketUuid, saved.TicketUuid);
    }

    [Fact]
    public async Task Capture_WithATicketAmount_KeepsIt()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["ticketUuid"] = Guid.NewGuid().ToString();
        body["ticketAmount"] = 850.5m;

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(850.5m, created.TicketAmount);
    }

    [Fact]
    public async Task Capture_WithATicketAmountButNoUuid_IgnoresTheAmount()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["ticketUuid"] = "   ";
        body["ticketAmount"] = 850.5m;

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Null(created.TicketUuid);
        Assert.Null(created.TicketAmount);
        Assert.False(created.HasTicket);
    }

    [Fact]
    public async Task Capture_WithAnInvalidTicketUuid_ReturnsErrorOnTicketUuid()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["ticketUuid"] = "not-a-uuid";

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ticketUuid", (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Fact]
    public async Task Capture_WithAnInactiveVehicle_ReturnsErrorOnVehicleId()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        (await SendAsync(HttpMethod.Put, $"/api/vehicles/{vehicle.Id}/status", companyA.Id, new { active = false })).EnsureSuccessStatusCode();

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicle.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
        Assert.Equal("El vehículo está dado de baja.", Assert.Single(problem.Errors["vehicleId"]));
        Assert.Empty(await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().ToListAsync()));
    }

    [Fact]
    public async Task Capture_WithAVehicleOfAnotherCompanyOrUnknown_ReturnsErrorOnVehicleId()
    {
        var vehicleOfB = await CreateVehicleAsync(companyB.Id, "BBB-222");

        foreach (var vehicleId in new[] { vehicleOfB.Id, Guid.NewGuid() })
        {
            var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicleId));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await ReadAsync<ProblemResponse>(response, ensureSuccess: false);
            Assert.Equal("El vehículo no existe.", Assert.Single(problem.Errors["vehicleId"]));
        }

        Assert.Empty(await QueryAsync(db => db.Set<FuelLoad>().IgnoreQueryFilters().ToListAsync()));
    }

    [Fact]
    public async Task Capture_WithoutFlags_DefaultsThemToTrue()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicle.Id)));

        Assert.True(created.FaceMatch);
        Assert.True(created.GpsOnStation);
        Assert.True(created.OdometerPhoto);
    }

    [Fact]
    public async Task Capture_WithFlagsSetToFalse_PersistsThem()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["faceMatch"] = false;
        body["gpsOnStation"] = false;
        body["odometerPhoto"] = false;

        var created = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.False(created.FaceMatch);
        Assert.False(created.GpsOnStation);
        Assert.False(created.OdometerPhoto);
        var saved = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().SingleAsync());
        Assert.False(saved.FaceMatch);
        Assert.False(saved.GpsOnStation);
        Assert.False(saved.OdometerPhoto);
    }

    [Fact]
    public async Task Preview_ReturnsTheSameEvaluationAsTheCaptureAndSavesNothing()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        await SeedStationPriceAsync(station.Id, 20m);
        var first = VehicleBody(vehicle.Id);
        first["loadDate"] = Today.AddDays(-2);
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, first));
        var loadsBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync());
        var checksBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        var body = VehicleBody(vehicle.Id);
        body["liters"] = 60m;

        var previewResponse = await PostLoadAsync("/api/fuel-loads/preview", companyA.Id, body);

        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = await ReadAsync<FuelLoadResponse>(previewResponse);
        Assert.Equal(loadsBefore, await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync()));
        var checksAfter = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().ToListAsync());
        Assert.Equal(checksBefore.Count, checksAfter.Count);
        Assert.Equal(
            checksBefore.OrderBy(c => c.Id).Select(c => (c.Id, c.Result, c.Reason)),
            checksAfter.OrderBy(c => c.Id).Select(c => (c.Id, c.Result, c.Reason)));

        var captured = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));
        Assert.Equal(LoadCheckResult.Alert, preview.Evaluation);
        Assert.Equal(captured.Evaluation, preview.Evaluation);
        Assert.Equal(captured.Amount, preview.Amount);
        Assert.Equal(captured.LoadLink, preview.LoadLink);
        Assert.Equal(
            captured.Checks.Select(c => (c.Control, c.Result, c.Severity, c.Reason, c.Formula)),
            preview.Checks.Select(c => (c.Control, c.Result, c.Severity, c.Reason, c.Formula)));
    }

    [Fact]
    public async Task Preview_WithInvalidData_ReturnsTheSameFieldErrorsAsTheCapture()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var body = VehicleBody(vehicle.Id);
        body["odometer"] = 0;
        body["amount"] = 10m;

        var preview = await ReadAsync<ProblemResponse>(await PostLoadAsync("/api/fuel-loads/preview", companyA.Id, body), ensureSuccess: false);
        var capture = await ReadAsync<ProblemResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body), ensureSuccess: false);

        Assert.Equal(capture.Errors.Keys.Order(), preview.Errors.Keys.Order());
        Assert.Equal(["liters", "odometer"], preview.Errors.Keys.Order());
    }

    [Fact]
    public async Task Preview_WithAVehicleOfAnotherCompany_ReturnsErrorOnVehicleId()
    {
        var vehicleOfB = await CreateVehicleAsync(companyB.Id, "BBB-222");

        var response = await PostLoadAsync("/api/fuel-loads/preview", companyA.Id, VehicleBody(vehicleOfB.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("vehicleId", (await ReadAsync<ProblemResponse>(response, ensureSuccess: false)).Errors.Keys);
    }

    [Fact]
    public async Task Preview_WhenTheCorporateDirectoryIsDown_Returns503()
    {
        await SetUpDriverWithVehicleAsync();
        factory.CorporateDirectory.Unavailable = true;
        var body = VehicleBody(Guid.NewGuid());
        body.Remove("vehicleId");
        body["cardNumber"] = "QR0001";

        var response = await PostLoadAsync("/api/fuel-loads/preview", companyA.Id, body);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task List_ReturnsTheNewFieldsAndOrdersTheSameDayByTime()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        var uuid = Guid.NewGuid();
        var evening = VehicleBody(vehicle.Id);
        evening["loadTime"] = "18:45";
        evening["loadDate"] = Today.AddDays(-1);
        evening["routeKm"] = 120.5m;
        evening["ticketUuid"] = uuid.ToString();
        var morning = VehicleBody(vehicle.Id);
        morning["loadTime"] = "07:15";
        var eveningLoad = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, evening));
        var morningLoad = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, morning));
        var previousDayBody = VehicleBody(vehicle.Id);
        previousDayBody["loadTime"] = "07:15";
        previousDayBody["loadDate"] = Today.AddDays(-2);
        var previousDay = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, previousDayBody));

        var page = await ListAsync(companyA.Id, "");

        Assert.Equal([eveningLoad.Id, morningLoad.Id, previousDay.Id], page.Items.Select(l => l.Id));
        var item = page.Items[0];
        Assert.Equal(new TimeOnly(18, 45), item.LoadTime);
        Assert.Equal(12000, item.Odometer);
        Assert.Equal(120.5m, item.RouteKm);
        Assert.Equal(uuid.ToString().ToUpperInvariant(), item.TicketUuid);
        Assert.True(item.HasTicket);
        Assert.False(page.Items[1].HasTicket);
    }

    [Fact]
    public async Task List_StillShowsLoadsCapturedBeforeTheFullCapture()
    {
        var legacyId = Guid.NewGuid();
        await QueryAsync(async db =>
        {
            db.Add(new FuelLoad
            {
                Id = legacyId,
                CompanyId = companyA.Id,
                CardNumber = "QR0001",
                FuelStationId = station.Id,
                LoadDate = Today.AddDays(-9),
                LoadTime = new TimeOnly(12, 0),
                Amount = 500m,
                PricePerLiter = 25m,
                Liters = 20m,
                FaceMatch = true,
                GpsOnStation = true,
                OdometerPhoto = true,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = "legacy",
            });
            await db.SaveChangesAsync();
            return 0;
        });

        var item = Assert.Single((await ListAsync(companyA.Id, "")).Items);

        Assert.Equal(legacyId, item.Id);
        Assert.Equal(new TimeOnly(12, 0), item.LoadTime);
        Assert.Null(item.Odometer);
        Assert.False(item.HasTicket);
    }

    [Fact]
    public async Task Capture_ByVehicle_DoesNotLeakAcrossCompanies()
    {
        var vehicleA = await CreateVehicleAsync(companyA.Id, "AAA-111");
        var vehicleB = await CreateVehicleAsync(companyB.Id, "BBB-222");
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, VehicleBody(vehicleA.Id)));
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyB.Id, VehicleBody(vehicleB.Id)));

        var itemA = Assert.Single((await ListAsync(companyA.Id, "")).Items);
        var itemB = Assert.Single((await ListAsync(companyB.Id, "")).Items);

        Assert.Equal("AAA-111", itemA.VehiclePlate);
        Assert.Equal("BBB-222", itemB.VehiclePlate);
    }

    private Dictionary<string, object?> VehicleBody(Guid vehicleId) => new()
    {
        ["vehicleId"] = vehicleId,
        ["fuelStationId"] = station.Id,
        ["loadDate"] = Today.AddDays(-1),
        ["loadTime"] = "08:30",
        ["liters"] = 34m,
        ["pricePerLiter"] = 25.54m,
        ["odometer"] = 12000,
    };

    private Task<HttpResponseMessage> PostLoadAsync(string url, Guid companyId, Dictionary<string, object?> body) =>
        SendAsync(HttpMethod.Post, url, companyId, body);

    private static LoadCheckResponse ExpectedConsumptionOf(FuelLoadResponse load) =>
        load.Checks.Single(c => c.Control == LoadControl.ExpectedConsumption);

    private async Task UpdateVehicleAsync(Guid vehicleId, decimal tankLiters, decimal kmPerLiter, decimal? kmPerDay) =>
        (await SendAsync(
            HttpMethod.Put,
            $"/api/vehicles/{vehicleId}",
            companyA.Id,
            new { tankLiters, combinedKmPerLiter = kmPerLiter, kmPerDay })).EnsureSuccessStatusCode();

    private async Task UpdatePerformanceToleranceAsync(Guid clientId, decimal percent) =>
        (await superadmin.PutAsJsonAsync($"/api/clients/{clientId}/settings", new { performanceTolerancePercent = percent, priceTolerancePercent = 20m, defaultKmPerDay = 120m, splittingWindowHours = 2m, restrictedHoursStart = 0, restrictedHoursEnd = 0, capMarginPercent = 15m, defaultDistanceKm = 9999.99m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" }))
            .EnsureSuccessStatusCode();

    private async Task<VehicleResponse> SetUpDriverWithVehicleAsync()
    {
        RegisterCorporateUser("user-ana", "QR0001");
        var vehicle = await CreateVehicleAsync(companyA.Id, "ABC-123");
        await CreateDriverAsync(companyA.Id, "user-ana", vehicle.Id, "QR0001");
        return vehicle;
    }

    private Task SeedStationPriceAsync(Guid stationId, decimal price, DateOnly? day = null, int hour = 8) =>
        QueryAsync(async db =>
        {
            db.Add(new FuelPrice
            {
                Id = Guid.NewGuid(),
                FuelStationId = stationId,
                FuelTypeId = FuelType.MagnaId,
                Price = price,
                EffectiveAt = MexicoTime.EndOfDay((day ?? Today).AddDays(-1)).AddHours(hour),
            });
            await db.SaveChangesAsync();
            return 0;
        });

    private Task SeedZonePriceAsync(decimal price) =>
        QueryAsync(async db =>
        {
            db.Add(new ReferencePrice
            {
                Id = Guid.NewGuid(),
                StateId = stateId,
                FuelTypeId = FuelType.MagnaId,
                CutoffDate = Today,
                Price = price,
                StationCount = 3,
                Origin = ReferencePriceOrigin.CneCalculated,
            });
            await db.SaveChangesAsync();
            return 0;
        });

    private async Task UpdatePriceToleranceAsync(Guid clientId, decimal percent) =>
        (await superadmin.PutAsJsonAsync($"/api/clients/{clientId}/settings", new { performanceTolerancePercent = 20m, priceTolerancePercent = percent, defaultKmPerDay = 120m, splittingWindowHours = 2m, restrictedHoursStart = 0, restrictedHoursEnd = 0, capMarginPercent = 15m, defaultDistanceKm = 9999.99m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" }))
            .EnsureSuccessStatusCode();

    private async Task AdjustTankAsync(Guid vehicleId, decimal tankLiters) =>
        (await SendAsync(
            HttpMethod.Put,
            $"/api/vehicles/{vehicleId}",
            companyA.Id,
            new { tankLiters, combinedKmPerLiter = 15m })).EnsureSuccessStatusCode();

    private async Task<PagedResponse<FuelLoadResponse>> ListAsync(Guid companyId, string query) =>
        await ReadAsync<PagedResponse<FuelLoadResponse>>(
            await SendAsync(HttpMethod.Get, $"/api/fuel-loads{query}", companyId));

    private async Task<FuelStationResponse> CreateStationAsync(string name) =>
        await ReadAsync<FuelStationResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/fuel-stations",
            companyId: null,
            new { name, stateId }));

    private async Task<FuelLoadResponse> CreateLoadAsync(
        string cardNumber,
        Guid stationId,
        DateOnly loadDate,
        decimal amount,
        decimal pricePerLiter) =>
        await ReadAsync<FuelLoadResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/fuel-loads",
            companyA.Id,
            new { cardNumber, fuelStationId = stationId, loadDate, loadTime = loadDate < Today ? Noon : Midnight, odometer = OdometerOf(loadDate), amount, pricePerLiter }));

    /// <summary>Odometer that grows 500 km per day, so loads on different days are coherent; loads on the same day share it.</summary>
    private static int OdometerOf(DateOnly day) => 5_000_000 + ((day.DayNumber - Today.DayNumber) * 500);

    private async Task<FuelLoadResponse> CaptureInCompanyBAsync(string cardNumber) =>
        await ReadAsync<FuelLoadResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/fuel-loads",
            companyB.Id,
            new { cardNumber, fuelStationId = station.Id, loadDate = Today, loadTime = Midnight, odometer = 1000, amount = 500m, pricePerLiter = 25m }));

    private void RegisterCorporateUser(string corporateUserId, params string[] cards)
    {
        factory.CorporateDirectory.Users["empresa-a"] = [new CorporateUser(corporateUserId, "Ana", null)];
        factory.CorporateDirectory.Cards["empresa-a"] = [.. cards.Select(card => new CorporateCard(corporateUserId, card))];
    }

    private async Task<DriverResponse> CreateDriverAsync(
        Guid companyId,
        string corporateUserId,
        Guid? vehicleId,
        string? cardNumber)
    {
        var driver = await ReadAsync<DriverResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/drivers",
            companyId,
            new { corporateUserId }));
        return await ReadAsync<DriverResponse>(await SendAsync(
            HttpMethod.Put,
            $"/api/drivers/{driver.Id}/assignment",
            companyId,
            new { vehicleId, cardNumber }));
    }

    private async Task<VehicleResponse> CreateVehicleAsync(Guid companyId, string plate) =>
        await ReadAsync<VehicleResponse>(await SendAsync(
            HttpMethod.Post,
            "/api/vehicles",
            companyId,
            new { plate, vehicleModelId = model.Id }));

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        return await ReadAsync<ClientResponse>(await superadmin.PostAsJsonAsync("/api/clients", new { externalId }));
    }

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

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<T> QueryForCompanyAsync<T>(Guid companyId, Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CompanyScope>().Use(companyId);
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, bool ensureSuccess = true)
    {
        if (ensureSuccess)
        {
            response.EnsureSuccessStatusCode();
        }

        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    private sealed record ProblemResponse(Dictionary<string, string[]> Errors);
}