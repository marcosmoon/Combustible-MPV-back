using System.Net;

using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;

namespace Combustible.Api.IntegrationTests.Modules.FuelLoads;

/// <summary><c>GET /api/fuel-loads/{id}</c>: the load with every control, its values and the review state of each alert.</summary>
[Collection(IntegrationCollection.Name)]
public class FuelLoadDetailTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Get_ReturnsTheAmountCapCalculationStepByStep()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var captured = await CaptureAsync(vehicle.Id, amount: 1_800m, liters: 72m);

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/fuel-loads/{captured.Id}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var load = await ReportScenario.ReadAsync<FuelLoadResponse>(response);
        Assert.Equal((captured.Id, "ABC-123", 1_800m), (load.Id, load.VehiclePlate, load.Amount));
        var cap = load.Checks.Single(c => c.Control == LoadControl.AmountCap);
        Assert.NotNull(cap.Formula);
        string[] steps = ["Distancia esperada", "Rendimiento", "Capacidad del tanque", "Litros esperados", "Precio de referencia", "Margen", "Monto tope", "Monto de la carga"];
        Assert.Equal(steps, steps.Where(s => cap.Values.Any(v => v.Name == s)));
        Assert.Equal(cap.Values.Single(v => v.Name == "Monto tope").Value, load.AmountCap);
        Assert.Equal(load.Checks.Count(c => c.Result == LoadCheckResult.Alert), load.AlertCount);
        Assert.All(load.Checks, c => Assert.NotEqual(Guid.Empty, c.Id));
        Assert.Equal(14, load.Checks.Count);
    }

    [Fact]
    public async Task Get_ShowsTheReviewStateOfEachAlertCheck()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var captured = await CaptureAsync(vehicle.Id, amount: 500m, liters: 20m, date: Today.AddDays(-20));
        var deadline = captured.Checks.Single(c => c.Control == LoadControl.TicketDeadline);
        Assert.Equal(LoadCheckResult.Alert, deadline.Result);
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{deadline.Id}/review", scenario.CompanyA.Id, new { reason = "Justified", note = "Ticket en camino" })).EnsureSuccessStatusCode();

        var load = await ReportScenario.ReadAsync<FuelLoadResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/fuel-loads/{captured.Id}", scenario.CompanyA.Id));

        var reviewed = load.Checks.Single(c => c.Control == LoadControl.TicketDeadline);
        Assert.Equal((AlertReviewStatus.Reviewed, "Ticket en camino", "test-superadmin"), (reviewed.ReviewStatus, reviewed.ReviewNote, reviewed.ReviewedBy));
        Assert.Equal(AlertReviewReason.Justified, reviewed.ReviewReason);
        Assert.NotNull(reviewed.ReviewedAt);
        Assert.All(load.Checks.Where(c => c.Control != LoadControl.TicketDeadline), c => Assert.Equal(AlertReviewStatus.Open, c.ReviewStatus));
        var inList = (await ReportScenario.ReadAsync<Api.Common.Paging.PagedResponse<FuelLoadResponse>>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, "/api/fuel-loads?onlyAlerts=true", scenario.CompanyA.Id))).Items.Single();
        Assert.Equal(AlertReviewStatus.Reviewed, inList.Checks.Single(c => c.Control == LoadControl.TicketDeadline).ReviewStatus);
    }

    [Fact]
    public async Task Get_OfAnUnknownLoad_ReturnsNotFound()
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/fuel-loads/{Guid.NewGuid()}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Isolation_ALoadOfAnotherCompanyIsNotFound()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var captured = await CaptureAsync(vehicle.Id, amount: 500m, liters: 20m);
        using var dispatcherB = await scenario.DispatcherOfAsync(scenario.CompanyB, "beto@empresa-b.mx");
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        var asB = await scenario.Send(dispatcherB, HttpMethod.Get, $"/api/fuel-loads/{captured.Id}", scenario.CompanyA.Id);
        var superadminInB = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/fuel-loads/{captured.Id}", scenario.CompanyB.Id);
        var asA = await scenario.Send(dispatcherA, HttpMethod.Get, $"/api/fuel-loads/{captured.Id}", null);

        Assert.Equal(HttpStatusCode.NotFound, asB.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, superadminInB.StatusCode);
        Assert.Equal(HttpStatusCode.OK, asA.StatusCode);
    }

    [Fact]
    public async Task Access_WithoutCredentialsOrCompany_IsRejected()
    {
        using var anonymous = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/fuel-loads/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Superadmin.GetAsync($"/api/fuel-loads/{Guid.NewGuid()}")).StatusCode);
    }

    private async Task<FuelLoadResponse> CaptureAsync(Guid vehicleId, decimal amount, decimal liters, DateOnly? date = null)
    {
        await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicleId, "QR0001");
        return await ReportScenario.ReadAsync<FuelLoadResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Post, "/api/fuel-loads", scenario.CompanyA.Id, new
        {
            cardNumber = "QR0001",
            fuelStationId = scenario.StationId,
            loadDate = date ?? Today.AddDays(-1),
            loadTime = "12:00",
            amount,
            pricePerLiter = amount / liters,
            odometer = 10_000,
            faceMatch = true,
            gpsOnStation = true,
            odometerPhoto = true,
        }));
    }
}