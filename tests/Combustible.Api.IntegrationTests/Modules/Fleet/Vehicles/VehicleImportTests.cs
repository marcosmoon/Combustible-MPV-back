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

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Vehicles;

[Collection(IntegrationCollection.Name)]
public class VehicleImportTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private HttpClient superadmin = null!;
    private Guid companyA;
    private Guid companyB;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
        await CreateModelAsync("Nissan", "Versa", 2024, FuelType.MagnaId);
        await CreateModelAsync("Nissan", "Versa", 2023, FuelType.MagnaId);
        await CreateModelAsync("Ford", "Ranger", 2024, FuelType.DieselId);
        await CreateModelAsync("Ford", "Ranger", 2024, FuelType.MagnaId);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static object Row(string plate, string brand, string model, int year, string? fuelType = null, decimal? tank = null, decimal? kmPerLiter = null, decimal? kmPerDay = null) =>
        new { plate, brand, model, year, fuelType, tankLiters = tank, kmPerLiter, kmPerDay };

    [Fact]
    public async Task Preview_ReportsWhatWouldHappenWithoutSavingAnything()
    {
        var response = await ImportAsync(companyA, apply: false, Row("aaa-111", "nissan", "versa", 2024), Row("BBB-222", "Nissan", "Versa", 2023));

        Assert.Equal((false, 2, 0, 0), (response.Applied, response.Created, response.Updated, response.Errors.Count));
        Assert.Empty((await ListAsync(companyA)).Items);
    }

    [Fact]
    public async Task Apply_CreatesTheVehiclesAndReimportingUpdatesByPlateWithoutDuplicating()
    {
        var first = await ImportAsync(companyA, apply: true, Row("AAA-111", "Nissan", "Versa", 2024, tank: 45m, kmPerLiter: 14.5m, kmPerDay: 120m));
        var second = await ImportAsync(companyA, apply: true, Row("AAA-111", "Nissan", "Versa", 2024, tank: 50m));

        Assert.Equal((1, 0), (first.Created, first.Updated));
        Assert.Equal((0, 1), (second.Created, second.Updated));
        var vehicle = Assert.Single((await ListAsync(companyA)).Items);
        Assert.Equal((50m, 14.5m, 120m), (vehicle.TankLiters, vehicle.CombinedKmPerLiter, vehicle.KmPerDay));
        Assert.Equal((VehicleValueSource.Adjusted, VehicleValueSource.Adjusted), (vehicle.TankSource, vehicle.PerformanceSource));
    }

    [Fact]
    public async Task Rows_ReportTheirOwnErrorsAndTheValidOnesAreStillImported()
    {
        var response = await ImportAsync(
            companyA,
            apply: true,
            Row("AAA-111", "Nissan", "Versa", 2024),
            Row("BBB-222", "Nissan", "Nada", 2024),
            Row("", "Nissan", "Versa", 2024),
            Row("CCC-333", "Ford", "Ranger", 2024),
            Row("DDD-444", "Ford", "Ranger", 2024, "Diésel"),
            Row("EEE-555", "Nissan", "Versa", 2024, tank: -5m));

        Assert.Equal(2, response.Created);
        Assert.Equal([2, 3, 4, 6], response.Errors.Select(e => e.Row));
        Assert.Contains("catálogo", response.Errors[0].Message);
        Assert.Contains("placa", response.Errors[1].Message);
        Assert.Contains("combustible", response.Errors[2].Message);
        Assert.Equal(["AAA-111", "DDD-444"], (await ListAsync(companyA)).Items.Select(v => v.Plate).Order());
    }

    [Fact]
    public async Task APlateThatExistsWithAnotherModel_IsAnErrorOfTheRow()
    {
        await ImportAsync(companyA, apply: true, Row("AAA-111", "Nissan", "Versa", 2024));

        var response = await ImportAsync(companyA, apply: true, Row("AAA-111", "Nissan", "Versa", 2023));

        Assert.Equal(0, response.Updated);
        Assert.Contains("otro modelo", Assert.Single(response.Errors).Message);
    }

    [Fact]
    public async Task EmptyFileOrOverTheLimit_ReturnsBadRequest()
    {
        var empty = await SendAsync(companyA, new { rows = Array.Empty<object>(), apply = false });
        var tooMany = await SendAsync(companyA, new
        {
            rows = Enumerable.Range(0, VehicleImportService.MaxRows + 1).Select(i => Row($"P-{i}", "Nissan", "Versa", 2024)).ToArray(),
            apply = false,
        });

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    [Fact]
    public async Task Import_IsIsolatedByCompany()
    {
        await ImportAsync(companyA, apply: true, Row("AAA-111", "Nissan", "Versa", 2024));

        var other = await ImportAsync(companyB, apply: true, Row("AAA-111", "Nissan", "Versa", 2024));

        Assert.Equal((1, 0), (other.Created, other.Updated));
        Assert.Single((await ListAsync(companyA)).Items);
        Assert.Single((await ListAsync(companyB)).Items);
    }

    private async Task<ImportVehiclesResponse> ImportAsync(Guid companyId, bool apply, params object[] rows) =>
        await ReadAsync<ImportVehiclesResponse>(await SendAsync(companyId, new { rows, apply }));

    private Task<HttpResponseMessage> SendAsync(Guid companyId, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/vehicles/batch") { Content = JsonContent.Create(body) };
        request.Headers.Add(CurrentCompany.HeaderName, companyId.ToString());
        return superadmin.SendAsync(request);
    }

    private async Task<PagedResponse<VehicleResponse>> ListAsync(Guid companyId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/vehicles");
        request.Headers.Add(CurrentCompany.HeaderName, companyId.ToString());
        return await ReadAsync<PagedResponse<VehicleResponse>>(await superadmin.SendAsync(request));
    }

    private async Task CreateModelAsync(string brand, string model, int year, Guid fuelTypeId) =>
        (await superadmin.PostAsJsonAsync("/api/vehicle-models", new
        {
            brand,
            model,
            year,
            fuelTypeId,
            combinedKmPerLiter = 14m,
            tankLiters = 41m,
        })).EnsureSuccessStatusCode();

    private async Task<Guid> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        return (await ReadAsync<ClientResponse>(await superadmin.PostAsJsonAsync("/api/clients", new { externalId }))).Id;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }
}