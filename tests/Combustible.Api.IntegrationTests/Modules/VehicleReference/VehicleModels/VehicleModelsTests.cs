using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.CatalogQuery;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.FuelTypes.ListFuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.VehicleReference.VehicleModels;

[Collection(IntegrationCollection.Name)]
public class VehicleModelsTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private Guid gasolineId;
    private Guid dieselId;
    private Guid electricId;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var run = new DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = ExternalDataSource.ConueeId,
            Status = DataSyncStatus.Succeeded,
            RequestedAt = DateTimeOffset.UtcNow,
        };
        var version = new VehicleCatalogVersion
        {
            Id = Guid.NewGuid(),
            Year = 2026,
            Sha256 = new string('a', 64),
            SourceUrl = "upload",
            FileName = "catalogo_rendimientos_2026.csv",
            ImportedAt = DateTimeOffset.UtcNow,
            DataSyncRunId = run.Id,
            TotalRows = 3,
        };
        db.AddRange(run, version);
        gasolineId = AddData(db, version.Id, "Acura", "ADX", "Gasolina", 16.0m);
        dieselId = AddData(db, version.Id, "Ford", "Ranger", "Diesel", 9.5m);
        electricId = AddData(db, version.Id, "Tesla", "Model 3", "Eléctrico", null);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static Guid AddData(AppDbContext db, Guid versionId, string brand, string model, string fuel, decimal? km)
    {
        var data = new VehicleReferenceData
        {
            Id = Guid.NewGuid(),
            VehicleCatalogVersionId = versionId,
            Year = 2026,
            Brand = brand,
            Model = model,
            FuelTypeText = fuel,
            CombinedKmPerLiter = km,
            IsApplicable = km is not null,
            NotApplicableReason = km is null ? "Eléctrico" : null,
        };
        db.Add(data);
        return data.Id;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<HttpResponseMessage> FromConueeAsync(Guid dataId, Guid? fuelTypeId, decimal? tank)
    {
        using var client = factory.CreateClient();
        return await client.PostAsJsonAsync("/api/vehicle-models/from-conuee", new { vehicleReferenceDataId = dataId, fuelTypeId, tankLiters = tank });
    }

    private static object Manual(string brand = "Nissan", string model = "Versa", int year = 2024, Guid? fuel = null, decimal km = 15m, decimal tank = 41m) =>
        new { brand, model, year, fuelTypeId = fuel ?? FuelType.MagnaId, combinedKmPerLiter = km, tankLiters = tank };

    [Fact]
    public async Task FromConuee_Gasoline_AcceptsMagnaAndCopiesOfficialData()
    {
        var response = await FromConueeAsync(gasolineId, FuelType.MagnaId, 50m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var model = await ReadAsync<VehicleModelResponse>(response);
        Assert.Equal(("Acura", "ADX", 2026, 16.0m, 50m, VehicleModelOrigin.Conuee), (model.Brand, model.Model, model.Year, model.CombinedKmPerLiter, model.TankLiters, model.Origin));
        Assert.Equal(gasolineId, model.VehicleReferenceDataId);
        Assert.Equal("catalogo_rendimientos_2026.csv", model.ConueeVersionFileName);
        Assert.Equal([FuelType.MagnaId, FuelType.PremiumId], model.AllowedFuelTypeIds);
        Assert.Equal($"/api/vehicle-models/{model.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task FromConuee_GasolineWithDiesel_ReturnsFuelError()
    {
        var errors = await ErrorsAsync(await FromConueeAsync(gasolineId, FuelType.DieselId, 50m));

        Assert.Contains("fuelTypeId", errors.Keys);
    }

    [Fact]
    public async Task FromConuee_GasolineWithoutFuel_RequiresChoosingOne()
    {
        var errors = await ErrorsAsync(await FromConueeAsync(gasolineId, null, 50m));

        Assert.Contains("fuelTypeId", errors.Keys);
    }

    [Fact]
    public async Task FromConuee_DieselWithoutFuel_AssignsDiesel()
    {
        var response = await FromConueeAsync(dieselId, null, 80m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var model = await ReadAsync<VehicleModelResponse>(response);
        Assert.Equal((FuelType.DieselId, "Diésel"), (model.FuelTypeId, model.FuelTypeName));
    }

    [Fact]
    public async Task FromConuee_DieselWithMagna_ReturnsFuelError()
    {
        var errors = await ErrorsAsync(await FromConueeAsync(dieselId, FuelType.MagnaId, 80m));

        Assert.Contains("fuelTypeId", errors.Keys);
    }

    [Fact]
    public async Task FromConuee_NotApplicableRecord_ReturnsBadRequest()
    {
        var errors = await ErrorsAsync(await FromConueeAsync(electricId, FuelType.MagnaId, 50m));

        Assert.Contains("vehicleReferenceDataId", errors.Keys);
    }

    [Fact]
    public async Task FromConuee_UnknownRecordOrZeroTank_ReturnsFieldErrors()
    {
        var unknown = await ErrorsAsync(await FromConueeAsync(Guid.NewGuid(), FuelType.MagnaId, 50m));
        var zeroTank = await ErrorsAsync(await FromConueeAsync(gasolineId, FuelType.MagnaId, 0m));

        Assert.Contains("vehicleReferenceDataId", unknown.Keys);
        Assert.Contains("tankLiters", zeroTank.Keys);
    }

    [Fact]
    public async Task Manual_MissingFields_ReturnsSpanishErrorsByCamelCaseField()
    {
        using var client = factory.CreateClient();

        var errors = await ErrorsAsync(await client.PostAsJsonAsync("/api/vehicle-models", new { }));

        Assert.Equal(
            ["brand", "combinedKmPerLiter", "fuelTypeId", "model", "tankLiters", "year"],
            errors.Keys.Order());
    }

    [Fact]
    public async Task Manual_ValidRequest_CreatesWithAllFuelsAllowed()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/vehicle-models", Manual());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var model = await ReadAsync<VehicleModelResponse>(response);
        Assert.Equal(VehicleModelOrigin.Manual, model.Origin);
        Assert.Null(model.VehicleReferenceDataId);
        Assert.Equal(3, model.AllowedFuelTypeIds.Count);
    }

    [Theory]
    [InlineData(0, "tankLiters")]
    [InlineData(-5, "tankLiters")]
    public async Task Manual_NonPositiveTank_ReturnsTankError(int tank, string field)
    {
        using var client = factory.CreateClient();

        var errors = await ErrorsAsync(await client.PostAsJsonAsync("/api/vehicle-models", Manual(tank: tank)));

        Assert.Contains(field, errors.Keys);
    }

    [Fact]
    public async Task Manual_YearOutOfRange_ReturnsYearError()
    {
        using var client = factory.CreateClient();

        var errors = await ErrorsAsync(await client.PostAsJsonAsync("/api/vehicle-models", Manual(year: 1980)));

        Assert.Contains("year", errors.Keys);
    }

    [Fact]
    public async Task Manual_Duplicate_ReturnsConflict()
    {
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/vehicle-models", Manual());

        var response = await client.PostAsJsonAsync("/api/vehicle-models", Manual(tank: 50m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(VehicleModelService.DuplicateMessage, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Put_OnManual_EditsEverything()
    {
        using var client = factory.CreateClient();
        var created = await ReadAsync<VehicleModelResponse>(await client.PostAsJsonAsync("/api/vehicle-models", Manual()));

        var response = await client.PutAsJsonAsync($"/api/vehicle-models/{created.Id}", Manual("Nissan", "Versa Advance", 2025, FuelType.PremiumId, 14m, 45m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadAsync<VehicleModelResponse>(response);
        Assert.Equal(("Versa Advance", 2025, FuelType.PremiumId, 45m), (updated.Model, updated.Year, updated.FuelTypeId, updated.TankLiters));
    }

    [Fact]
    public async Task Put_OnConuee_RejectsOfficialChangesButAllowsTankAndAllowedFuel()
    {
        using var client = factory.CreateClient();
        var created = await ReadAsync<VehicleModelResponse>(await FromConueeAsync(gasolineId, FuelType.MagnaId, 50m));
        var url = $"/api/vehicle-models/{created.Id}";

        var brandChange = await client.PutAsJsonAsync(url, Manual("Otra", "ADX", 2026, FuelType.MagnaId, 16m, 50m));
        var tankChange = await client.PutAsJsonAsync(url, Manual("Acura", "ADX", 2026, FuelType.PremiumId, 16m, 55m));
        var badFuel = await client.PutAsJsonAsync(url, Manual("Acura", "ADX", 2026, FuelType.DieselId, 16m, 55m));

        Assert.Equal(HttpStatusCode.BadRequest, brandChange.StatusCode);
        Assert.Contains("Los datos oficiales de CONUEE no se pueden editar.", await brandChange.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, tankChange.StatusCode);
        var updated = await ReadAsync<VehicleModelResponse>(tankChange);
        Assert.Equal((55m, FuelType.PremiumId), (updated.TankLiters, updated.FuelTypeId));
        Assert.Contains("fuelTypeId", (await ErrorsAsync(badFuel)).Keys);
    }

    [Fact]
    public async Task Get_UnknownId_ReturnsNotFound_AndListFiltersByOriginAndSearch()
    {
        using var client = factory.CreateClient();
        await FromConueeAsync(gasolineId, FuelType.MagnaId, 50m);
        await client.PostAsJsonAsync("/api/vehicle-models", Manual());

        var missing = await client.GetAsync($"/api/vehicle-models/{Guid.NewGuid()}");
        var manual = await ReadAsync<PagedResponse<VehicleModelResponse>>(await client.GetAsync("/api/vehicle-models?origin=Manual"));
        var search = await ReadAsync<PagedResponse<VehicleModelResponse>>(await client.GetAsync("/api/vehicle-models?search=acura"));

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("Nissan", Assert.Single(manual.Items).Brand);
        Assert.Equal("Acura", Assert.Single(search.Items).Brand);
    }

    [Fact]
    public async Task Catalog_ExposesAllowedFuelTypeIds_EmptyWhenNotApplicable()
    {
        using var client = factory.CreateClient();

        var page = await ReadAsync<PagedResponse<CatalogItemResponse>>(await client.GetAsync("/api/conuee-catalog"));

        Assert.Equal([FuelType.DieselId], page.Items.Single(i => i.Brand == "Ford").AllowedFuelTypeIds);
        Assert.Equal([FuelType.MagnaId, FuelType.PremiumId], page.Items.Single(i => i.Brand == "Acura").AllowedFuelTypeIds);
        Assert.Empty(page.Items.Single(i => i.Brand == "Tesla").AllowedFuelTypeIds);
    }

    [Fact]
    public async Task FuelTypes_ReturnsTheThreeSeededTypes()
    {
        using var client = factory.CreateClient();

        var fuels = await ReadAsync<List<FuelTypeResponse>>(await client.GetAsync("/api/fuel-types"));

        Assert.Equal(["Diésel", "Magna", "Premium"], fuels.Select(f => f.Name));
        Assert.Equal(3, fuels.Select(f => f.CneCode).Distinct().Count());
    }
}