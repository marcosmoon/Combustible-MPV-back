using System.Net;

using Combustible.Api.Modules.Dashboard.Summary;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.IntegrationTests.Modules.Dashboard;

[Collection(IntegrationCollection.Name)]
public class DashboardTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Get_WithoutLoads_ReturnsZerosAndEveryDayOfTheRange()
    {
        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal(Today, dashboard.To);
        Assert.Equal(Today.AddDays(-29), dashboard.From);
        Assert.Equal((0, 0m, 0m, 0m, 0, 0, 0, 0), (dashboard.LoadsCount, dashboard.TotalAmount, dashboard.TotalLiters, dashboard.AveragePricePerLiter, dashboard.UnauthorizedCount, dashboard.OpenAlertsCount, dashboard.OpenCriticalAlertsCount, dashboard.PendingTicketCount));
        Assert.Equal(30, dashboard.Daily.Count);
        Assert.All(dashboard.Daily, d => Assert.Equal((0m, 0m, false), (d.Amount, d.Liters, d.HasOpenCriticalAlert)));
        Assert.Equal(Enumerable.Range(0, 30).Select(i => Today.AddDays(-29 + i)), dashboard.Daily.Select(d => d.Date));
        Assert.Empty(dashboard.VehicleRisk);
    }

    [Fact]
    public async Task Get_SumsOnlyAuthorizedLoadsOfThePeriod_AndCountsTheUnauthorizedApart()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m, liters: 20m, ticketUuid: Guid.NewGuid().ToString());
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-29), amount: 300m, liters: 10m);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-30), amount: 999m, liters: 99m);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 1_800m, liters: 60m, authorized: false);
        await scenario.SeedLoadAsync(scenario.CompanyA, null, Today.AddDays(-2), amount: 100m, liters: 4m);

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal(3, dashboard.LoadsCount);
        Assert.Equal(900m, dashboard.TotalAmount);
        Assert.Equal(34m, dashboard.TotalLiters);
        Assert.Equal(26.471m, dashboard.AveragePricePerLiter);
        Assert.Equal(1, dashboard.UnauthorizedCount);
        Assert.Equal(2, dashboard.PendingTicketCount);
        Assert.Equal(500m, dashboard.Daily[^1].Amount);
        Assert.Equal(20m, dashboard.Daily[^1].Liters);
        Assert.Equal(300m, dashboard.Daily[0].Amount);
        Assert.Equal(100m, dashboard.Daily.Single(d => d.Date == Today.AddDays(-2)).Amount);
        Assert.Equal(0m, dashboard.Daily.Single(d => d.Date == Today.AddDays(-1)).Amount);
    }

    [Fact]
    public async Task Get_ChangesTheRangeWithDays()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-1), amount: 200m);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-100), amount: 70m);

        var one = await GetAsync(scenario.CompanyA.Id, "?days=1");
        var long_ = await GetAsync(scenario.CompanyA.Id, "?days=365");

        Assert.Equal(Today, one.From);
        Assert.Single(one.Daily);
        Assert.Equal(500m, one.TotalAmount);
        Assert.Equal(365, long_.Daily.Count);
        Assert.Equal(770m, long_.TotalAmount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(366)]
    public async Task Get_WithDaysOutOfRange_ReturnsBadRequestOnDays(int days)
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/dashboard?days={days}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("days", (await ReportScenario.ReadAnyAsync<Problem>(response)).Errors.Keys);
    }

    [Fact]
    public async Task Get_ScoresOpenAlertsWithTheSeverityWeights_AndIgnoresReviewedOnes()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var driverId = await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id);
        await scenario.SeedLoadAsync(
            scenario.CompanyA,
            vehicle.Id,
            Today.AddDays(-3),
            driverId: driverId,
            checks:
            [
                SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical),
                SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Medium),
                SeedCheck.Alert(LoadControl.Schedule, LoadCheckSeverity.Low, reviewed: true),
                SeedCheck.Alert(LoadControl.Splitting, LoadCheckSeverity.Critical, reviewed: true),
            ]);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-40), checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)]);

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        var risk = Assert.Single(dashboard.VehicleRisk);
        Assert.Equal((vehicle.Id, "ABC-123", "Ana", 14, 1, 1, 0, 1), (risk.VehicleId, risk.Plate, risk.DriverName, risk.Score, risk.CriticalCount, risk.MediumCount, risk.LowCount, risk.LoadsCount));
        Assert.Equal(2, dashboard.OpenAlertsCount);
        Assert.Equal(1, dashboard.OpenCriticalAlertsCount);
    }

    [Fact]
    public async Task Get_LowAlertsWeighOne_AndTheVehiclesAreSortedByScore()
    {
        var calm = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var low = await scenario.CreateVehicleAsync(scenario.CompanyA, "BBB-222");
        var critical = await scenario.CreateVehicleAsync(scenario.CompanyA, "CCC-333");
        await scenario.SeedLoadAsync(scenario.CompanyA, calm.Id, Today);
        await scenario.SeedLoadAsync(scenario.CompanyA, low.Id, Today, checks: [SeedCheck.Alert(LoadControl.Schedule, LoadCheckSeverity.Low), SeedCheck.Alert(LoadControl.OdometerConsistency, LoadCheckSeverity.Low)]);
        await scenario.SeedLoadAsync(scenario.CompanyA, critical.Id, Today, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)]);

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal(["CCC-333", "BBB-222", "AAA-111"], dashboard.VehicleRisk.Select(v => v.Plate));
        Assert.Equal([10, 2, 0], dashboard.VehicleRisk.Select(v => v.Score));
        Assert.Null(dashboard.VehicleRisk[0].DriverName);
    }

    [Fact]
    public async Task Get_VehicleRiskIsTheTopTenAndIncludesDeactivatedVehicles()
    {
        for (var i = 0; i < 11; i++)
        {
            var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, $"V-{i:00}", active: i != 10);
            await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks: i == 10 ? [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)] : []);
        }

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal(10, dashboard.VehicleRisk.Count);
        Assert.Equal("V-10", dashboard.VehicleRisk[0].Plate);
        Assert.Equal(11, dashboard.LoadsCount);
    }

    [Fact]
    public async Task Get_MarksTheDaysWithAnOpenCriticalAlert_AndUnmarksThemWhenReviewed()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var criticalId = Guid.NewGuid();
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-4), checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical, id: criticalId)]);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-2), checks: [SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Medium)]);

        var open = await GetAsync(scenario.CompanyA.Id, "");
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{criticalId}/review", scenario.CompanyA.Id, new { reason = "Justified", note = "Justificada" })).EnsureSuccessStatusCode();
        var reviewed = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal([Today.AddDays(-4)], open.Daily.Where(d => d.HasOpenCriticalAlert).Select(d => d.Date));
        Assert.Equal(2, open.OpenAlertsCount);
        Assert.DoesNotContain(reviewed.Daily, d => d.HasOpenCriticalAlert);
        Assert.Equal(1, reviewed.OpenAlertsCount);
        Assert.Equal(0, reviewed.VehicleRisk.Single().CriticalCount);
        Assert.Equal(4, reviewed.VehicleRisk.Single().Score);
    }

    [Fact]
    public async Task Get_CountsTheReviewedAlertsAndTheConfirmedOnesAsHits()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var confirmedId = Guid.NewGuid();
        var justifiedId = Guid.NewGuid();
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks:
        [
            SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical, id: confirmedId),
            SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Medium, id: justifiedId),
            SeedCheck.Alert(LoadControl.Schedule, LoadCheckSeverity.Low),
        ]);
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{confirmedId}/review", scenario.CompanyA.Id, new { reason = "ConfirmedDeviation", note = "Real" })).EnsureSuccessStatusCode();
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{justifiedId}/review", scenario.CompanyA.Id, new { reason = "DataError", note = "Dato mal capturado" })).EnsureSuccessStatusCode();

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal((2, 1, 1), (dashboard.ReviewedAlertsCount, dashboard.ConfirmedAlertsCount, dashboard.OpenAlertsCount));
    }

    [Fact]
    public async Task Get_CountsEachUnauthorizedLoadAsOneAlert_InTheIndicatorsAndTheRisk()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var driverId = await scenario.CreateDriverAsync(scenario.CompanyA, "Ana", vehicle.Id);
        await scenario.SeedLoadAsync(
            scenario.CompanyA,
            vehicle.Id,
            Today,
            driverId: driverId,
            authorized: false,
            checks:
            [
                SeedCheck.Alert(LoadControl.AmountCap, LoadCheckSeverity.Critical),
                SeedCheck.Alert(LoadControl.OdometerPhoto, LoadCheckSeverity.Medium),
            ]);

        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal((1, 1, 1, 0, 0m), (dashboard.UnauthorizedCount, dashboard.OpenAlertsCount, dashboard.OpenCriticalAlertsCount, dashboard.LoadsCount, dashboard.TotalAmount));
        Assert.True(dashboard.Daily[^1].HasOpenCriticalAlert);
        var risk = Assert.Single(dashboard.VehicleRisk);
        Assert.Equal((10, 1, 0, 0), (risk.Score, risk.CriticalCount, risk.MediumCount, risk.LoadsCount));
    }

    [Fact]
    public async Task Get_CountsTheReviewOfAnUnauthorizedLoad()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var alertId = Guid.NewGuid();
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, authorized: false, checks: [SeedCheck.Alert(LoadControl.AmountCap, LoadCheckSeverity.Critical, id: alertId)]);

        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/alerts/{alertId}/review", scenario.CompanyA.Id, new { reason = "ConfirmedDeviation", note = "Real" })).EnsureSuccessStatusCode();
        var dashboard = await GetAsync(scenario.CompanyA.Id, "");

        Assert.Equal((0, 1, 1, 0m), (dashboard.OpenAlertsCount, dashboard.ReviewedAlertsCount, dashboard.ConfirmedAlertsCount, dashboard.EstimatedLossTotal));
    }

    [Fact]
    public async Task Isolation_EachCompanyOnlySeesItsOwnNumbers()
    {
        var vehicleA = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicleA.Id, Today, amount: 500m, liters: 20m, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)]);
        await scenario.SeedLoadAsync(scenario.CompanyB, vehicleB.Id, Today, amount: 111m, liters: 5m, authorized: false);
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");
        using var dispatcherB = await scenario.DispatcherOfAsync(scenario.CompanyB, "beto@empresa-b.mx");

        // A dispatcher's company header is ignored.
        var ofA = await ReportScenario.ReadAsync<DashboardResponse>(await scenario.Send(dispatcherA, HttpMethod.Get, "/api/dashboard", scenario.CompanyB.Id));
        var ofB = await ReportScenario.ReadAsync<DashboardResponse>(await scenario.Send(dispatcherB, HttpMethod.Get, "/api/dashboard", scenario.CompanyA.Id));

        Assert.Equal((500m, 1, 0, "AAA-111"), (ofA.TotalAmount, ofA.OpenAlertsCount, ofA.UnauthorizedCount, ofA.VehicleRisk.Single().Plate));
        Assert.Equal((0m, 0, 1, 0), (ofB.TotalAmount, ofB.OpenAlertsCount, ofB.UnauthorizedCount, ofB.VehicleRisk.Count));
    }

    [Fact]
    public async Task Access_WithoutCredentialsOrCompany_IsRejected()
    {
        using var anonymous = factory.CreateAnonymousClient();
        using var unlinked = factory.CreateDispatcherClient("kc-sin-empresa");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unlinked.GetAsync("/api/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Superadmin.GetAsync("/api/dashboard")).StatusCode);
    }

    private async Task<DashboardResponse> GetAsync(Guid companyId, string query) =>
        await ReportScenario.ReadAsync<DashboardResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/dashboard{query}", companyId));

    private sealed record Problem(Dictionary<string, string[]> Errors);
}