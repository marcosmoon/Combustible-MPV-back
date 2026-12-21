using System.Net;

using Combustible.Api.Modules.Dashboard.SpendReport;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.IntegrationTests.Modules.Dashboard;

[Collection(IntegrationCollection.Name)]
public class SpendReportTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Get_GroupsByVehicle_WithTotalsAndAveragePrice()
    {
        var a = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var b = await scenario.CreateVehicleAsync(scenario.CompanyA, "BBB-222");
        await scenario.SeedLoadAsync(scenario.CompanyA, a.Id, Today.AddDays(-1), amount: 500m, liters: 20m);
        await scenario.SeedLoadAsync(scenario.CompanyA, a.Id, Today, amount: 300m, liters: 10m);
        await scenario.SeedLoadAsync(scenario.CompanyA, b.Id, Today, amount: 1_000m, liters: 40m);

        var report = await GetAsync("");

        Assert.Equal("vehicle", report.GroupBy);
        Assert.Equal((Today.AddDays(-29), Today), (report.From, report.To));
        Assert.Equal((1_800m, 70m, 3), (report.Totals.Amount, report.Totals.Liters, report.Totals.LoadsCount));
        var item = report.Items.Single(i => i.Id == a.Id);
        Assert.Equal(("AAA-111", 800m, 30m, 2, 26.667m), (item.Name, item.Amount, item.Liters, item.LoadsCount, item.AveragePricePerLiter));
    }

    [Fact]
    public async Task Get_GroupsByDriver_AndScoresTheAlertsOfTheirLoads()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var ana = await scenario.CreateDriverAsync(scenario.CompanyA, "Ana Pérez", vehicle.Id);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m, liters: 20m, driverId: ana,
            checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical), SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Low, reviewed: true)]);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 100m, liters: 4m);

        var report = await GetAsync("?groupBy=driver");

        Assert.Equal("driver", report.GroupBy);
        var driver = report.Items.Single(i => i.Id == ana);
        Assert.Equal(("Ana Pérez", 10, 1, 0, 0), (driver.Name, driver.Score, driver.CriticalCount, driver.MediumCount, driver.LowCount));
        var unassigned = report.Items.Single(i => i.Id is null);
        Assert.Equal(("Sin asignar", 100m, 1), (unassigned.Name, unassigned.Amount, unassigned.LoadsCount));
        Assert.Equal((600m, 24m, 2), (report.Totals.Amount, report.Totals.Liters, report.Totals.LoadsCount));
    }

    [Fact]
    public async Task Get_IgnoresUnauthorizedLoadsAndLoadsOutsideThePeriod()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-40), amount: 900m, liters: 30m);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 400m, liters: 10m, authorized: false);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-2), amount: 250m, liters: 10m);

        var narrow = await GetAsync("?days=30");
        var wide = await GetAsync("?days=365");

        Assert.Equal((250m, 1), (narrow.Totals.Amount, narrow.Totals.LoadsCount));
        Assert.Equal((1_150m, 2), (wide.Totals.Amount, wide.Totals.LoadsCount));
    }

    [Fact]
    public async Task Get_SortsByRiskScoreThenAmount_AndGroupsUnassignedLoads()
    {
        var rich = await scenario.CreateVehicleAsync(scenario.CompanyA, "RICH-1");
        var risky = await scenario.CreateVehicleAsync(scenario.CompanyA, "RISK-1");
        await scenario.SeedLoadAsync(scenario.CompanyA, rich.Id, Today, amount: 5_000m, liters: 200m);
        await scenario.SeedLoadAsync(scenario.CompanyA, risky.Id, Today, amount: 100m, liters: 4m,
            checks: [SeedCheck.Alert(LoadControl.FuelPrice, LoadCheckSeverity.Medium)]);
        await scenario.SeedLoadAsync(scenario.CompanyA, null, Today, amount: 50m, liters: 2m);

        var items = (await GetAsync("")).Items;

        Assert.Equal(["RISK-1", "RICH-1", "Sin asignar"], items.Select(i => i.Name));
        Assert.Equal(4, items[0].Score);
        Assert.Null(items[2].Id);
    }

    [Theory]
    [InlineData("?days=0", "days")]
    [InlineData("?days=366", "days")]
    [InlineData("?groupBy=route", "groupBy")]
    public async Task Get_WithInvalidParameters_ReturnsBadRequest(string query, string key)
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/reports/spend{query}", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(key, (await ReportScenario.ReadAnyAsync<Problem>(response)).Errors.Keys);
    }

    [Fact]
    public async Task Isolation_EachCompanyOnlySeesItsOwnLoads()
    {
        var vehicleA = await scenario.CreateVehicleAsync(scenario.CompanyA, "AAA-111");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicleA.Id, Today, amount: 500m, liters: 20m);
        await scenario.SeedLoadAsync(scenario.CompanyB, vehicleB.Id, Today, amount: 900m, liters: 30m);
        using var dispatcherA = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        var report = await ReportScenario.ReadAsync<SpendReportResponse>(await scenario.Send(dispatcherA, HttpMethod.Get, "/api/reports/spend", scenario.CompanyB.Id));

        Assert.Equal("AAA-111", Assert.Single(report.Items).Name);
        Assert.Equal(500m, report.Totals.Amount);
    }

    [Fact]
    public async Task Access_WithoutCredentialsOrCompany_IsRejected()
    {
        using var anonymous = factory.CreateAnonymousClient();
        using var unlinked = factory.CreateDispatcherClient("kc-sin-empresa");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/reports/spend")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/reports/spend/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unlinked.GetAsync("/api/reports/spend")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Superadmin.GetAsync("/api/reports/spend")).StatusCode);
    }

    [Fact]
    public async Task Export_ReturnsACsvWithHeaderAndOneRowPerItem()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m, liters: 20m);

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, "/api/reports/spend/export?days=30", scenario.CompanyA.Id);
        var lines = (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("gasto.csv", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal("Vehículo,Gasto,Litros,Cargas,Precio promedio por litro,Puntaje de alertas,Críticas,Medias,Bajas", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("ABC-123,500.00,20.00,1,25,0,0,0,0", lines[1]);
    }

    [Fact]
    public async Task Export_GroupedByDriver_UsesTheDriverHeaderAndNames()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var ana = await scenario.CreateDriverAsync(scenario.CompanyA, "Ana Pérez", vehicle.Id);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m, liters: 20m, driverId: ana);

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, "/api/reports/spend/export?days=30&groupBy=driver", scenario.CompanyA.Id);
        var lines = (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("Conductor,", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Ana Pérez,500.00,20.00,1", lines[1]);
    }

    [Fact]
    public async Task Export_WithInvalidFilters_ReturnsBadRequest()
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, "/api/reports/spend/export?days=0&groupBy=route", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<SpendReportResponse> GetAsync(string query) =>
        await ReportScenario.ReadAsync<SpendReportResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/reports/spend{query}", scenario.CompanyA.Id));

    private sealed record Problem(Dictionary<string, string[]> Errors);
}