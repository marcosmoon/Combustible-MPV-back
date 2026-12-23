using System.Globalization;
using System.Net;

using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.IntegrationTests.Modules.Exports;

[Collection(IntegrationCollection.Name)]
public class ExportTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public Task InitializeAsync() => scenario.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<(HttpResponseMessage Response, string[] Lines)> GetAsync(Guid companyId, string url)
    {
        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Get, url, companyId);
        var text = response.IsSuccessStatusCode ? (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF') : string.Empty;
        return (response, text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task Loads_ExportsTheFilteredListWithSpanishHeadersAndFormats()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var other = await scenario.CreateVehicleAsync(scenario.CompanyA, "XYZ-999");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 500m, liters: 20m, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)]);
        await scenario.SeedLoadAsync(scenario.CompanyA, other.Id, Today);

        var (response, lines) = await GetAsync(scenario.CompanyA.Id, $"/api/fuel-loads/export?vehicleId={vehicle.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("cargas.csv", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        Assert.StartsWith("Fecha,Hora,Placa,Conductor", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("ABC-123", lines[1]);
        Assert.Contains($"{Today:dd/MM/yyyy}", lines[1]);
        Assert.Contains("500", lines[1]);
        Assert.Contains("Con alertas", lines[1]);
        Assert.DoesNotContain("XYZ-999", string.Join('\n', lines));
    }

    [Fact]
    public async Task Alerts_ExportsTheFilteredAlertsAndNotTheOtherCompanys()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical), SeedCheck.Alert(LoadControl.Schedule, LoadCheckSeverity.Low)]);
        await scenario.SeedLoadAsync(scenario.CompanyB, vehicleB.Id, Today, checks: [SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical)]);

        var all = await GetAsync(scenario.CompanyA.Id, "/api/alerts/export");
        var critical = await GetAsync(scenario.CompanyA.Id, "/api/alerts/export?severity=Critical");

        Assert.Equal(3, all.Lines.Length);
        Assert.Equal(2, critical.Lines.Length);
        Assert.Contains("Crítica", critical.Lines[1]);
        Assert.Contains("Capacidad del tanque", critical.Lines[1]);
        Assert.DoesNotContain("BBB-222", string.Join('\n', all.Lines));
    }

    [Fact]
    public async Task Performance_ExportsOneRowPerVehicle()
    {
        await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");

        var (response, lines) = await GetAsync(scenario.CompanyA.Id, "/api/vehicles/performance/export?days=30");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("Placa,Activo,Rendimiento esperado", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("ABC-123,Sí,", lines[1]);
    }

    [Fact]
    public async Task Loss_ExportsTheLoadsBehindTheDashboardAmountAndNotTheOtherCompanys()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var vehicleB = await scenario.CreateVehicleAsync(scenario.CompanyB, "BBB-222");
        var tank = SeedCheck.Alert(LoadControl.TankCapacity, LoadCheckSeverity.Critical) with
        {
            Values = [(FuelControls.LitersName, 60m), (FuelControls.TankName, 50m)],
        };
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, amount: 1_500m, liters: 60m, checks: [tank]);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, checks: [SeedCheck.Passed(LoadControl.TankCapacity)]);
        await scenario.SeedLoadAsync(scenario.CompanyB, vehicleB.Id, Today, amount: 1_500m, liters: 60m, checks: [tank]);

        var (response, lines) = await GetAsync(scenario.CompanyA.Id, "/api/dashboard/loss/export?days=30");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("Fecha,Hora,Placa,Conductor,Litros de exceso", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("ABC-123", lines[1]);
        var cells = lines[1].Split(',');
        Assert.Equal([10m, 250m, 0m, 250m], cells[4..].Select(c => decimal.Parse(c, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("/api/dashboard/loss/export?days=0", HttpStatusCode.BadRequest)]
    [InlineData("/api/fuel-loads/export?vehicleId=00000000-0000-0000-0000-000000000001", HttpStatusCode.NotFound)]
    [InlineData("/api/alerts/export?from=2026-12-31&to=2026-01-01", HttpStatusCode.BadRequest)]
    [InlineData("/api/vehicles/performance/export?days=0", HttpStatusCode.BadRequest)]
    public async Task InvalidFilters_AreRejectedLikeTheLists(string url, HttpStatusCode expected)
    {
        var (response, _) = await GetAsync(scenario.CompanyA.Id, url);

        Assert.Equal(expected, response.StatusCode);
    }
}