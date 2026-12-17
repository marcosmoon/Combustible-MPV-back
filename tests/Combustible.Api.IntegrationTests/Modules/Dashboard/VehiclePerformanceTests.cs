using System.Net;

using Combustible.Api.Modules.Dashboard.VehiclePerformance;
using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.IntegrationTests.Modules.Dashboard;

[Collection(IntegrationCollection.Name)]
public class VehiclePerformanceTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Get_ComputesTheActualYieldFromTheOdometerIntervals()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await SeedAsync(vehicle.Id, Today.AddDays(-8), 1_000, 30m);
        await SeedAsync(vehicle.Id, Today.AddDays(-5), 1_300, 20m);
        await SeedAsync(vehicle.Id, Today.AddDays(-2), 1_700, 30m);

        var item = Assert.Single((await GetAsync(scenario.CompanyA.Id, "")).Items);

        Assert.Equal((vehicle.Id, "ABC-123", 15m, VehicleValueSource.Catalog), (item.VehicleId, item.Plate, item.ExpectedKmPerLiter, item.ExpectedSource));
        Assert.Equal((700m, 50m, 3), (item.KmTravelled, item.LitersUsed, item.LoadsCount));
        Assert.Equal(14m, item.ActualKmPerLiter);
        Assert.Equal(-6.67m, item.DeviationPercent);
        Assert.True(item.Active);
    }

    [Fact]
    public async Task Get_WithFewerThanTwoLoadsWithOdometer_HasNoActualYield()
    {
        var one = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var none = await scenario.CreateVehicleAsync(scenario.CompanyA, "BBB-222");
        var noOdometer = await scenario.CreateVehicleAsync(scenario.CompanyA, "CCC-333");
        await SeedAsync(one.Id, Today, 1_000, 30m);
        await SeedAsync(noOdometer.Id, Today.AddDays(-2), null, 30m);
        await SeedAsync(noOdometer.Id, Today, 1_000, 30m);

        var items = (await GetAsync(scenario.CompanyA.Id, "")).Items;

        Assert.Equal(3, items.Count);
        Assert.All(items, i =>
        {
            Assert.Null(i.ActualKmPerLiter);
            Assert.Null(i.DeviationPercent);
            Assert.Equal((0m, 0m), (i.KmTravelled, i.LitersUsed));
        });
        Assert.Equal([1, 0, 2], [items.Single(i => i.VehicleId == one.Id).LoadsCount, items.Single(i => i.VehicleId == none.Id).LoadsCount, items.Single(i => i.VehicleId == noOdometer.Id).LoadsCount]);
    }

    [Fact]
    public async Task Get_SortsTheWorstDeviationFirst_AndVehiclesWithoutDataLast()
    {
        var good = await scenario.CreateVehicleAsync(scenario.CompanyA, "GOOD-1");
        var bad = await scenario.CreateVehicleAsync(scenario.CompanyA, "BAD-1");
        var noData = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-0");
        await SeedAsync(good.Id, Today.AddDays(-4), 1_000, 20m);
        await SeedAsync(good.Id, Today.AddDays(-2), 1_320, 20m);
        await SeedAsync(bad.Id, Today.AddDays(-4), 1_000, 20m);
        await SeedAsync(bad.Id, Today.AddDays(-2), 1_100, 20m);
        await SeedAsync(noData.Id, Today, 5_000, 20m);

        var items = (await GetAsync(scenario.CompanyA.Id, "")).Items;

        Assert.Equal(["BAD-1", "GOOD-1", "AAA-0"], items.Select(i => i.Plate));
        Assert.Equal([-66.67m, 6.67m], items.Take(2).Select(i => i.DeviationPercent!.Value));
        Assert.Equal([5m, 16m], items.Take(2).Select(i => i.ActualKmPerLiter!.Value));
    }

    [Fact]
    public async Task Get_IgnoresUnauthorizedLoadsAndLoadsOutsideThePeriod()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await SeedAsync(vehicle.Id, Today.AddDays(-100), 500, 30m);
        await SeedAsync(vehicle.Id, Today.AddDays(-6), 1_000, 20m);
        await SeedAsync(vehicle.Id, Today.AddDays(-4), 1_150, 10m, authorized: false);
        await SeedAsync(vehicle.Id, Today.AddDays(-2), 1_300, 20m);

        var item = Assert.Single((await GetAsync(scenario.CompanyA.Id, "?days=30")).Items);
        var wide = Assert.Single((await GetAsync(scenario.CompanyA.Id, "?days=365")).Items);

        Assert.Equal((300m, 20m, 15m, 2), (item.KmTravelled, item.LitersUsed, item.ActualKmPerLiter, item.LoadsCount));
        Assert.Equal(0m, item.DeviationPercent);
        Assert.Equal((800m, 40m, 3), (wide.KmTravelled, wide.LitersUsed, wide.LoadsCount));
    }

    [Fact]
    public async Task Get_SkipsAnIntervalWhoseOdometerDoesNotGoUp()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await SeedAsync(vehicle.Id, Today.AddDays(-6), 1_000, 20m);
        await SeedAsync(vehicle.Id, Today.AddDays(-4), 900, 20m);
        await SeedAsync(vehicle.Id, Today.AddDays(-2), 1_200, 20m);

        var item = Assert.Single((await GetAsync(scenario.CompanyA.Id, "")).Items);

        Assert.Equal((300m, 20m), (item.KmTravelled, item.LitersUsed));
    }

    [Fact]
    public async Task Get_IncludesDeactivatedVehicles_TheScoreOfTheirOpenAlerts_AndTheTolerance()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "OLD-001", active: false);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-1), odometer: 1_000, checks: [SeedCheck.Alert(Api.Modules.FuelLoads.LoadControl.TankCapacity, Api.Modules.FuelLoads.LoadCheckSeverity.Critical), SeedCheck.Alert(Api.Modules.FuelLoads.LoadControl.FuelPrice, Api.Modules.FuelLoads.LoadCheckSeverity.Medium, reviewed: true)]);

        var response = await GetAsync(scenario.CompanyA.Id, "");

        var item = Assert.Single(response.Items);
        Assert.False(item.Active);
        Assert.Equal(10, item.Score);
        Assert.Equal(20m, response.ToleranceMarkPercent);
        Assert.Equal((Today.AddDays(-89), Today), (response.From, response.To));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public async Task Get_WithDaysOutOfRange_ReturnsBadRequestOnDays(int days)
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/vehicles/performance?days={days}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("days", (await ReportScenario.ReadAnyAsync<Problem>(response)).Errors.Keys);
    }

    [Fact]
    public async Task Isolation_EachCompanyOnlySeesItsOwnVehicles()
    {
        var vehicleA = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        await SeedAsync(vehicleA.Id, Today.AddDays(-2), 1_000, 20m);
        await SeedAsync(vehicleB.Id, Today.AddDays(-2), 1_000, 20m, company: scenario.CompanyB);
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        var items = (await ReportScenario.ReadAsync<VehiclePerformanceResponse>(await scenario.Send(dispatcherA, HttpMethod.Get, "/api/vehicles/performance", scenario.CompanyB.Id))).Items;

        Assert.Equal("AAA-111", Assert.Single(items).Plate);
        Assert.Equal(1, items[0].LoadsCount);
    }

    [Fact]
    public async Task Access_WithoutCredentialsOrCompany_IsRejected()
    {
        using var anonymous = factory.CreateAnonymousClient();
        using var unlinked = factory.CreateDispatcherClient("kc-sin-empresa");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/vehicles/performance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unlinked.GetAsync("/api/vehicles/performance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Superadmin.GetAsync("/api/vehicles/performance")).StatusCode);
    }

    private Task SeedAsync(Guid vehicleId, DateOnly date, int? odometer, decimal liters, bool authorized = true, Api.Modules.ClientsAndAccess.Clients.ClientResponse? company = null) =>
        scenario.SeedLoadAsync(company ?? scenario.CompanyA, vehicleId, date, amount: liters * 25m, liters: liters, odometer: odometer, authorized: authorized);

    private async Task<VehiclePerformanceResponse> GetAsync(Guid companyId, string query) =>
        await ReportScenario.ReadAsync<VehiclePerformanceResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/vehicles/performance{query}", companyId));

    private sealed record Problem(Dictionary<string, string[]> Errors);
}