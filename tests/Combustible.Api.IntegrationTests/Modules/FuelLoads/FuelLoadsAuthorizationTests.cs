using System.Net;
using System.Net.Http.Json;

using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary>Pre-authorization controls (identity, GPS, odometer photo), the amount cap, the company modes and the authorization of a load.</summary>
public partial class FuelLoadsTests
{
    private static readonly LoadControl[] ReconciliationControls =
    [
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

    [Fact]
    public async Task Authorization_CleanLoad_IsAuthorizedWithItsFourPreChecksPassed()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");

        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 20m);

        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
        foreach (var control in new[] { LoadControl.Identity, LoadControl.Gps, LoadControl.OdometerPhoto, LoadControl.AmountCap })
        {
            Assert.Equal(LoadCheckResult.Passed, ControlOf(load, control).Result);
        }

        Assert.Equal(14, load.Checks.Count);
        Assert.Equal(LoadAuthorization.Authorized, (await StoredLoadAsync(load.Id)).Authorization);
    }

    [Fact]
    public async Task Authorization_BlockingIdentityFailure_LeavesTheLoadUnauthorizedAndNotReconciled()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var body = CapBody(vehicle.Id, Base, "10:00", 10_000, 20m);
        body["faceMatch"] = false;

        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var load = await ReadAsync<FuelLoadResponse>(response);
        Assert.Equal(LoadAuthorization.Unauthorized, load.Authorization);
        var identity = ControlOf(load, LoadControl.Identity);
        Assert.Equal(LoadCheckResult.Alert, identity.Result);
        Assert.Equal(LoadCheckSeverity.Critical, identity.Severity);
        Assert.Equal(LoadCheckResult.Alert, load.Evaluation);
        Assert.All(ReconciliationControls, control =>
        {
            var check = ControlOf(load, control);
            Assert.Equal(LoadCheckResult.NotEvaluated, check.Result);
            Assert.Equal("Carga no autorizada.", check.Reason);
        });
        Assert.Equal(LoadAuthorization.Unauthorized, (await StoredLoadAsync(load.Id)).Authorization);
        var stored = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().Where(c => c.FuelLoadId == load.Id).CountAsync());
        Assert.Equal(14, stored);
        var listed = Assert.Single((await ListAsync(companyA.Id, "")).Items);
        Assert.Equal(LoadAuthorization.Unauthorized, listed.Authorization);
    }

    [Fact]
    public async Task Authorization_InformativeGpsFailure_KeepsTheLoadAuthorizedWithTheAlert()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var body = CapBody(vehicle.Id, Base, "10:00", 10_000, 20m);
        body["gpsOnStation"] = false;

        var load = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
        var gps = ControlOf(load, LoadControl.Gps);
        Assert.Equal(LoadCheckResult.Alert, gps.Result);
        Assert.Equal(LoadCheckSeverity.Critical, gps.Severity);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(load, LoadControl.Splitting).Result);
    }

    [Fact]
    public async Task Authorization_InformativeOdometerPhotoFailure_IsAMediumAlertAndStaysAuthorized()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var body = CapBody(vehicle.Id, Base, "10:00", 10_000, 20m);
        body["odometerPhoto"] = false;

        var load = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
        Assert.Equal(LoadCheckSeverity.Medium, ControlOf(load, LoadControl.OdometerPhoto).Severity);
    }

    [Fact]
    public async Task Authorization_ChangingTheModesInTheSettings_TakesEffectOnTheNextLoad()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await UpdateModesAsync(companyA.Id, identity: "Informative", amountCap: "Blocking", gps: "Blocking", odometerPhoto: "Blocking");
        var flags = CapBody(vehicle.Id, Base, "08:00", 10_000, 20m);
        flags["faceMatch"] = false;
        var identityOnly = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, flags));
        var gps = CapBody(vehicle.Id, Base, "12:00", 10_100, 20m, routeKm: 200m);
        gps["gpsOnStation"] = false;
        var gpsOnly = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, gps));
        var photo = CapBody(vehicle.Id, Base, "16:00", 10_200, 20m, routeKm: 200m);
        photo["odometerPhoto"] = false;
        var photoOnly = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, photo));

        Assert.Equal(LoadAuthorization.Authorized, identityOnly.Authorization);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(identityOnly, LoadControl.Identity).Result);
        Assert.Equal(LoadAuthorization.Unauthorized, gpsOnly.Authorization);
        Assert.Equal(LoadAuthorization.Unauthorized, photoOnly.Authorization);
    }

    [Fact]
    public async Task Authorization_InformativeAmountCap_AlertsButAuthorizes()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await UpdateModesAsync(companyA.Id, identity: "Blocking", amountCap: "Informative", gps: "Informative", odometerPhoto: "Informative");

        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 20.91m, routeKm: 209m);

        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
        Assert.Equal(LoadCheckResult.Alert, ControlOf(load, LoadControl.AmountCap).Result);
    }

    [Fact]
    public async Task AmountCap_WorkedExample_PassesAtTheCapAndAlertsOneCentOver()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");

        var atCap = await CaptureCapAsync(vehicle.Id, Base, "08:00", 10_000, 20.9m, routeKm: 209m);
        var over = await PostLoadAsync("/api/fuel-loads", companyA.Id, CapBody(vehicle.Id, Base, "12:00", 10_300, 20.91m, routeKm: 209m));

        var cap = ControlOf(atCap, LoadControl.AmountCap);
        Assert.Equal(LoadCheckResult.Passed, cap.Result);
        Assert.Equal(
            [
                new LoadCheckValue("Distancia esperada", 209m, "km", LoadCheckValueOrigin.Capture),
                new LoadCheckValue("Rendimiento", 11.5m, "km/L", LoadCheckValueOrigin.Adjusted),
                new LoadCheckValue("Capacidad del tanque", 80m, "L", LoadCheckValueOrigin.Adjusted),
                new LoadCheckValue("Litros esperados", 18.17m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Precio de referencia", 24m, "MXN/L", LoadCheckValueOrigin.Station),
                new LoadCheckValue("Margen", 15m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Monto tope", 501.60m, "MXN", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Monto de la carga", 501.60m, "MXN", LoadCheckValueOrigin.Capture),
            ],
            cap.Values);
        Assert.Equal("importe > mín(distancia ÷ rendimiento, tanque) × precio de referencia × (1 + margen)", cap.Formula);
        var alerted = await ReadAsync<FuelLoadResponse>(over);
        var alert = ControlOf(alerted, LoadControl.AmountCap);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Critical, alert.Severity);
        Assert.Equal(LoadAuthorization.Unauthorized, alerted.Authorization);
    }

    [Fact]
    public async Task AmountCap_WithAFarRoute_IsCappedByTheTank()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");

        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 92m, routeKm: 1000m);

        var cap = ControlOf(load, LoadControl.AmountCap);
        Assert.Equal(LoadCheckResult.Passed, cap.Result);
        Assert.Equal(80m, cap.Values.Single(v => v.Name == "Litros esperados").Value);
        Assert.Equal(2208m, cap.Values.Single(v => v.Name == "Monto tope").Value);
        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
    }

    [Fact]
    public async Task AmountCap_WithoutRouteOrPreviousLoad_UsesTheDefaultDistanceOfTheCompany()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await UpdateModesAsync(companyA.Id, margin: 0m, defaultDistance: 115m);

        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 10m);

        var cap = ControlOf(load, LoadControl.AmountCap);
        Assert.Equal(new LoadCheckValue("Distancia esperada", 115m, "km", LoadCheckValueOrigin.ClientSettings), cap.Values[0]);
        Assert.Equal(10m, cap.Values.Single(v => v.Name == "Litros esperados").Value);
        Assert.Equal(240m, cap.Values.Single(v => v.Name == "Monto tope").Value);
        Assert.Equal(LoadCheckResult.Passed, cap.Result);
    }

    [Fact]
    public async Task AmountCap_WithAPreviousLoad_UsesTheDaysSinceItTimesKmPerDay()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await CaptureCapAsync(vehicle.Id, Today.AddDays(-10), "10:00", 10_000, 20m);

        var load = await CaptureCapAsync(vehicle.Id, Today.AddDays(-6), "10:00", 10_500, 20m);

        var cap = ControlOf(load, LoadControl.AmountCap);
        Assert.Equal(new LoadCheckValue("Días desde la carga anterior", 4m, "días", LoadCheckValueOrigin.Calculated), cap.Values[0]);
        Assert.Equal(new LoadCheckValue("Km por día", 120m, "km/día", LoadCheckValueOrigin.CompanyDefault), cap.Values[1]);
        Assert.Equal(new LoadCheckValue("Distancia esperada", 480m, "km", LoadCheckValueOrigin.Calculated), cap.Values[2]);
        Assert.Equal(41.74m, cap.Values.Single(v => v.Name == "Litros esperados").Value);
    }

    [Fact]
    public async Task AmountCap_OnTheSameDayAsThePreviousLoad_UsesAQuarterOfADay()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await CaptureCapAsync(vehicle.Id, Base, "08:00", 10_000, 20m);

        var load = await CaptureCapAsync(vehicle.Id, Base, "14:00", 10_100, 10m);

        var cap = ControlOf(load, LoadControl.AmountCap);
        Assert.Equal(0.25m, cap.Values[0].Value);
        Assert.Equal(30m, cap.Values[2].Value);
        Assert.Equal(LoadCheckResult.Alert, cap.Result);
    }

    [Fact]
    public async Task AmountCap_WithoutReferencePrice_IsNotEvaluatedWithItsReason()
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, "CAP-NOREF");
        await UpdateVehicleAsync(vehicle.Id, 80m, 11.5m, null);

        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 20m);

        var cap = ControlOf(load, LoadControl.AmountCap);
        Assert.Equal(LoadCheckResult.NotEvaluated, cap.Result);
        Assert.Equal("No hay precio de referencia para la estación ni para su zona.", cap.Reason);
        Assert.Equal(LoadAuthorization.Authorized, load.Authorization);
    }

    [Fact]
    public async Task AmountCap_WithoutVehicle_IsNotEvaluatedButTheFlagsStillBlock()
    {
        var body = new Dictionary<string, object?>
        {
            ["cardNumber"] = "QR0001",
            ["fuelStationId"] = station.Id,
            ["loadDate"] = Base,
            ["loadTime"] = "10:00",
            ["liters"] = 20m,
            ["pricePerLiter"] = 24m,
            ["odometer"] = 10_000,
            ["faceMatch"] = false,
        };

        var load = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));

        Assert.Equal(LoadCheckResult.NotEvaluated, ControlOf(load, LoadControl.AmountCap).Result);
        Assert.Equal("La carga no tiene vehículo.", ControlOf(load, LoadControl.AmountCap).Reason);
        Assert.Equal(LoadAuthorization.Unauthorized, load.Authorization);
        Assert.All(ReconciliationControls, control => Assert.Equal("Carga no autorizada.", ControlOf(load, control).Reason));
    }

    [Fact]
    public async Task AmountCap_ChangingTheMarginLater_DoesNotChangeStoredChecks()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var load = await CaptureCapAsync(vehicle.Id, Base, "10:00", 10_000, 20.9m, routeKm: 209m);

        await UpdateModesAsync(companyA.Id, margin: 0m);

        var stored = await StoredCheckAsync(load.Id, LoadControl.AmountCap);
        Assert.Equal(LoadCheckResult.Passed, stored.Result);
        Assert.Equal(501.60m, stored.Values!.Single(v => v.Name == "Monto tope").Value);
        Assert.Equal(LoadAuthorization.Authorized, (await StoredLoadAsync(load.Id)).Authorization);
    }

    [Fact]
    public async Task Neighbours_AnUnauthorizedLoadIsNotThePreviousOdometerNorAFractioningNeighbour()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var first = await CaptureCapAsync(vehicle.Id, Base, "08:00", 10_000, 20m);
        var unauthorizedBody = CapBody(vehicle.Id, Base, "10:30", 50_000, 20m);
        unauthorizedBody["faceMatch"] = false;
        var unauthorized = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, unauthorizedBody));
        var firstBefore = await StoredCheckAsync(first.Id, LoadControl.Splitting);

        var next = await CaptureCapAsync(vehicle.Id, Base, "11:00", 10_100, 20m, routeKm: 200m);

        Assert.Equal(LoadAuthorization.Unauthorized, unauthorized.Authorization);
        var odometer = ControlOf(next, LoadControl.OdometerConsistency);
        Assert.Equal(LoadCheckResult.Passed, odometer.Result);
        Assert.Equal(10_000m, odometer.Values.Single(v => v.Name == "Odómetro anterior").Value);
        Assert.Equal(LoadCheckResult.Passed, ControlOf(next, LoadControl.Splitting).Result);
        Assert.Equal(LoadCheckResult.Passed, (await StoredCheckAsync(first.Id, LoadControl.Splitting)).Result);
        Assert.Equal(firstBefore.Result, (await StoredCheckAsync(first.Id, LoadControl.Splitting)).Result);
        Assert.Equal(LoadCheckResult.NotEvaluated, (await StoredCheckAsync(unauthorized.Id, LoadControl.OdometerConsistency)).Result);
    }

    [Fact]
    public async Task Neighbours_AnUnauthorizedLoadIsNotThePreviousLoadForTheDaysOfTheAmountCap()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        await CaptureCapAsync(vehicle.Id, Today.AddDays(-10), "10:00", 10_000, 20m);
        var unauthorizedBody = CapBody(vehicle.Id, Today.AddDays(-2), "10:00", 10_900, 20m);
        unauthorizedBody["faceMatch"] = false;
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, unauthorizedBody));

        var load = await CaptureCapAsync(vehicle.Id, Today.AddDays(-1), "10:00", 11_000, 20m);

        Assert.Equal(9m, ControlOf(load, LoadControl.AmountCap).Values.Single(v => v.Name == "Días desde la carga anterior").Value);
    }

    [Fact]
    public async Task Neighbours_AnUnauthorizedLoadDoesNotFormAConsumptionGroupNorMovesThePreviousDay()
    {
        var vehicle = await SetUpDriverWithVehicleAsync();
        var first = VehicleBody(vehicle.Id);
        first["loadDate"] = Today.AddDays(-10);
        first["odometer"] = 10_000;
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, first));
        var unauthorizedBody = VehicleBody(vehicle.Id);
        unauthorizedBody["loadDate"] = Today.AddDays(-2);
        unauthorizedBody["odometer"] = 10_500;
        unauthorizedBody["faceMatch"] = false;
        var unauthorized = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, unauthorizedBody));
        var lastBody = VehicleBody(vehicle.Id);
        lastBody["loadDate"] = Today.AddDays(-1);
        lastBody["odometer"] = 10_900;

        var last = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, lastBody));

        Assert.Equal(LoadAuthorization.Unauthorized, unauthorized.Authorization);
        Assert.Equal("Carga no autorizada.", ControlOf(unauthorized, LoadControl.ExpectedConsumption).Reason);
        Assert.Equal(9m, ControlOf(last, LoadControl.ExpectedConsumption).Values.Single(v => v.Name == "Días desde la carga anterior").Value);
        Assert.Equal(10_000m, ControlOf(last, LoadControl.OdometerConsistency).Values.Single(v => v.Name == "Odómetro anterior").Value);
    }

    [Fact]
    public async Task Preview_OfAnUnauthorizedLoad_MatchesTheCaptureAndLeavesNoRows()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var body = CapBody(vehicle.Id, Base, "10:00", 10_000, 20m);
        body["faceMatch"] = false;
        var loadsBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync());
        var checksBefore = await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync());

        var previewResponse = await PostLoadAsync("/api/fuel-loads/preview", companyA.Id, body);

        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = await ReadAsync<FuelLoadResponse>(previewResponse);
        Assert.Equal(loadsBefore, await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().CountAsync()));
        Assert.Equal(checksBefore, await QueryForCompanyAsync(companyA.Id, db => db.Set<LoadCheck>().CountAsync()));
        var captured = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, body));
        Assert.Equal(LoadAuthorization.Unauthorized, preview.Authorization);
        Assert.Equal(captured.Authorization, preview.Authorization);
        Assert.Equal(
            captured.Checks.Select(c => (c.Control, c.Result, c.Severity, c.Reason, c.Formula, c.Values)),
            preview.Checks.Select(c => (c.Control, c.Result, c.Severity, c.Reason, c.Formula, c.Values)));
    }

    [Fact]
    public async Task List_FiltersByAuthorizationAndComposesWithTheOtherFilters()
    {
        var vehicle = await CreateCapVehicleAsync("CAP-001");
        var withTicket = CapBody(vehicle.Id, Base, "08:00", 10_000, 20m);
        withTicket["ticketUuid"] = Guid.NewGuid().ToString();
        var authorized = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, withTicket));
        var blocked = CapBody(vehicle.Id, Base, "12:00", 10_100, 20m, routeKm: 200m);
        blocked["faceMatch"] = false;
        var unauthorized = await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, blocked));

        var onlyUnauthorized = await ListAsync(companyA.Id, "?authorization=Unauthorized");
        var onlyAuthorized = await ListAsync(companyA.Id, "?authorization=Authorized");
        var all = await ListAsync(companyA.Id, "");
        var withAlerts = await ListAsync(companyA.Id, $"?authorization=Authorized&onlyAlerts=true&vehicleId={vehicle.Id}");
        var invalid = await SendAsync(HttpMethod.Get, "/api/fuel-loads?authorization=Maybe", companyA.Id);

        Assert.Equal(unauthorized.Id, Assert.Single(onlyUnauthorized.Items).Id);
        Assert.Equal(1, onlyUnauthorized.Total);
        Assert.Equal(authorized.Id, Assert.Single(onlyAuthorized.Items).Id);
        Assert.Equal(2, all.Total);
        Assert.Empty(withAlerts.Items);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Authorization_IsIsolatedByCompany()
    {
        var vehicleA = await CreateCapVehicleAsync("CAP-001");
        var blocked = CapBody(vehicleA.Id, Base, "12:00", 10_100, 20m);
        blocked["faceMatch"] = false;
        await ReadAsync<FuelLoadResponse>(await PostLoadAsync("/api/fuel-loads", companyA.Id, blocked));
        await UpdateModesAsync(companyB.Id, identity: "Informative");

        var ofB = await ListAsync(companyB.Id, "?authorization=Unauthorized");
        var ofA = await ListAsync(companyA.Id, "?authorization=Unauthorized");
        var cardLoadOfB = await ReadAsync<FuelLoadResponse>(await PostLoadAsync(
            "/api/fuel-loads",
            companyB.Id,
            new Dictionary<string, object?>
            {
                ["cardNumber"] = "QR0009",
                ["fuelStationId"] = station.Id,
                ["loadDate"] = Base,
                ["loadTime"] = "10:00",
                ["liters"] = 20m,
                ["pricePerLiter"] = 24m,
                ["odometer"] = 10_000,
                ["faceMatch"] = false,
            }));

        Assert.Empty(ofB.Items);
        Assert.Single(ofA.Items);
        Assert.Equal(LoadAuthorization.Authorized, cardLoadOfB.Authorization);
        Assert.Equal(ControlMode.Blocking, (await ReadSettingsAsync(companyA.Id)).IdentityMode);
        Assert.Equal(ControlMode.Informative, (await ReadSettingsAsync(companyB.Id)).IdentityMode);
    }

    private async Task<ClientSettingsResponse> ReadSettingsAsync(Guid clientId) =>
        await ReadAsync<ClientSettingsResponse>(await superadmin.GetAsync($"/api/clients/{clientId}/settings"));

    private async Task<FuelLoad> StoredLoadAsync(Guid loadId) =>
        await QueryForCompanyAsync(companyA.Id, db => db.Set<FuelLoad>().AsNoTracking().SingleAsync(l => l.Id == loadId));

    /// <summary>Vehicle with an 80 L tank and 11.5 km/L and a station reference price of 24.00 MXN/L, so the amount cap is computable.</summary>
    private async Task<VehicleResponse> CreateCapVehicleAsync(string plate)
    {
        var vehicle = await CreateVehicleAsync(companyA.Id, plate);
        await UpdateVehicleAsync(vehicle.Id, 80m, 11.5m, null);
        await SeedStationPriceAsync(station.Id, 24m, Today.AddDays(-30));
        return vehicle;
    }

    private Dictionary<string, object?> CapBody(Guid vehicleId, DateOnly day, string time, int odometer, decimal liters, decimal? routeKm = null)
    {
        var body = SequenceBody(vehicleId, day, time, odometer, liters);
        body["pricePerLiter"] = 24m;
        if (routeKm is { } km)
        {
            body["routeKm"] = km;
        }

        return body;
    }

    private async Task<FuelLoadResponse> CaptureCapAsync(Guid vehicleId, DateOnly day, string time, int odometer, decimal liters, decimal? routeKm = null)
    {
        var response = await PostLoadAsync("/api/fuel-loads", companyA.Id, CapBody(vehicleId, day, time, odometer, liters, routeKm));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<FuelLoadResponse>(response);
    }

    private async Task UpdateModesAsync(
        Guid clientId,
        string identity = "Blocking",
        string amountCap = "Blocking",
        string gps = "Informative",
        string odometerPhoto = "Informative",
        decimal margin = 15m,
        decimal defaultDistance = 9999.99m) =>
        (await superadmin.PutAsJsonAsync(
            $"/api/clients/{clientId}/settings",
            new
            {
                performanceTolerancePercent = 20m,
                priceTolerancePercent = 5m,
                defaultKmPerDay = 120m,
                splittingWindowHours = 2m,
                restrictedHoursStart = 0,
                restrictedHoursEnd = 0,
                capMarginPercent = margin,
                defaultDistanceKm = defaultDistance,
                ticketDeadlineDays = 5,
                ticketAmountTolerancePercent = 1m,
                identityMode = identity,
                amountCapMode = amountCap,
                gpsMode = gps,
                odometerPhotoMode = odometerPhoto,
            })).EnsureSuccessStatusCode();
}