using System.Net;
using System.Text.Json;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices.ListReferencePrices;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.StationsAndPrices;

[Collection(IntegrationCollection.Name)]
public class ReferencePricesQueryTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private Guid queretaroId;
    private Guid jaliscoId;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        queretaroId = (await db.States.SingleAsync(s => s.CveEnt == "22")).Id;
        jaliscoId = (await db.States.SingleAsync(s => s.CveEnt == "14")).Id;
        db.AddRange(
            NewPrice(queretaroId, FuelType.MagnaId, new DateOnly(2026, 12, 7), 23.025m, 2),
            NewPrice(queretaroId, FuelType.PremiumId, new DateOnly(2026, 12, 7), 25.5m, 1),
            NewPrice(queretaroId, FuelType.MagnaId, new DateOnly(2026, 12, 6), 22.95m, 1),
            NewPrice(jaliscoId, FuelType.MagnaId, new DateOnly(2026, 12, 7), 24m, 3));
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static ReferencePrice NewPrice(Guid stateId, Guid fuelTypeId, DateOnly cutoffDate, decimal price, int stationCount) => new()
    {
        Id = Guid.NewGuid(),
        StateId = stateId,
        FuelTypeId = fuelTypeId,
        CutoffDate = cutoffDate,
        Price = price,
        Origin = ReferencePriceOrigin.CneCalculated,
        StationCount = stationCount,
    };

    private async Task<PagedResponse<ReferencePriceResponse>> GetAsync(string query)
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync($"/api/reference-prices{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonSerializer.Deserialize<PagedResponse<ReferencePriceResponse>>(
            await response.Content.ReadAsStringAsync(), Json)!;
    }

    [Fact]
    public async Task List_ReturnsLatestCutoffFirstWithStateAndFuelNames()
    {
        var page = await GetAsync("?page=1&pageSize=20");

        Assert.Equal(4, page.Total);
        Assert.Equal(
            ["Jalisco", "Querétaro", "Querétaro", "Querétaro"],
            page.Items.Select(i => i.StateName));
        Assert.Equal(
            [new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 6)],
            page.Items.Select(i => i.CutoffDate));
        Assert.Equal(
            ["Magna", "Magna", "Premium", "Magna"],
            page.Items.Select(i => i.FuelTypeName));
        var first = page.Items[0];
        Assert.Equal((24m, ReferencePriceOrigin.CneCalculated, 3), (first.Price, first.Origin, first.StationCount));
    }

    [Fact]
    public async Task List_FiltersByStateAndFuel()
    {
        var byState = await GetAsync($"?stateId={queretaroId}&page=1&pageSize=20");
        var byFuel = await GetAsync($"?fuelTypeId={FuelType.MagnaId}&page=1&pageSize=20");

        Assert.Equal(3, byState.Total);
        Assert.All(byState.Items, item => Assert.Equal(queretaroId, item.StateId));
        Assert.Equal(3, byFuel.Total);
        Assert.All(byFuel.Items, item => Assert.Equal(FuelType.MagnaId, item.FuelTypeId));
    }

    [Fact]
    public async Task List_Paginates()
    {
        var page = await GetAsync("?page=2&pageSize=2");

        Assert.Equal((2, 2, 4), (page.Page, page.PageSize, page.Total));
        Assert.Equal(["Querétaro", "Querétaro"], page.Items.Select(i => i.StateName));
        Assert.Equal(
            [new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 6)],
            page.Items.Select(i => i.CutoffDate));
    }
}