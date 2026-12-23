using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.Lookup;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.StationsAndPrices;

[Collection(IntegrationCollection.Name)]
public class PriceLookupTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly DateOnly LoadDay = new(2026, 12, 10);

    private Guid stateId;
    private Guid otherStateId;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        stateId = (await db.States.SingleAsync(s => s.CveEnt == "22")).Id;
        otherStateId = (await db.States.SingleAsync(s => s.CveEnt == "14")).Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task StationPriceWinsOverTheZoneReference()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(
            StationPrice(station, FuelType.MagnaId, 24m, LoadDay.AddDays(-3)),
            StationPrice(station, FuelType.MagnaId, 25m, LoadDay.AddDays(-1)),
            ZonePrice(stateId, FuelType.MagnaId, 22m, LoadDay.AddDays(-1)));

        var reference = await GetAsync(station, FuelType.MagnaId, LoadDay);

        Assert.NotNull(reference);
        Assert.Equal(25m, reference.Price);
        Assert.Equal(PriceReferenceOrigin.Station, reference.Origin);
        Assert.Equal(LoadDay.AddDays(-1), reference.AsOf);
        Assert.Null(reference.ZoneName);
    }

    [Fact]
    public async Task ThePriceEffectiveDuringTheLoadDayCounts()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(StationPrice(station, FuelType.MagnaId, 25m, LoadDay, new TimeOnly(22, 30)));

        var reference = await GetAsync(station, FuelType.MagnaId, LoadDay);

        Assert.Equal(25m, reference?.Price);
    }

    [Fact]
    public async Task ThePreviousPriceIsTheOneInForceBeforeTheLoadDay()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(
            StationPrice(station, FuelType.MagnaId, 26m, LoadDay.AddDays(-2)),
            StationPrice(station, FuelType.MagnaId, 25m, LoadDay));

        var reference = await GetAsync(station, FuelType.MagnaId, LoadDay);

        Assert.Equal((25m, 26m), (reference!.Price, reference.PreviousPrice));
    }

    [Fact]
    public async Task APriceEffectiveAfterTheLoadDateDoesNotCount()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(StationPrice(station, FuelType.MagnaId, 25m, LoadDay.AddDays(1), new TimeOnly(0, 30)));

        Assert.Null(await GetAsync(station, FuelType.MagnaId, LoadDay));
    }

    [Fact]
    public async Task WithoutStationPrice_FallsBackToTheLatestZoneReferenceOnOrBeforeTheDate()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(
            ZonePrice(stateId, FuelType.MagnaId, 21m, LoadDay.AddDays(-5)),
            ZonePrice(stateId, FuelType.MagnaId, 22m, LoadDay),
            ZonePrice(stateId, FuelType.MagnaId, 23m, LoadDay.AddDays(2)),
            ZonePrice(otherStateId, FuelType.MagnaId, 30m, LoadDay));

        var reference = await GetAsync(station, FuelType.MagnaId, LoadDay);

        Assert.NotNull(reference);
        Assert.Equal(22m, reference.Price);
        Assert.Equal(PriceReferenceOrigin.Zone, reference.Origin);
        Assert.Equal(LoadDay, reference.AsOf);
        Assert.Equal("Querétaro", reference.ZoneName);
    }

    [Fact]
    public async Task StationWithoutStateAndWithoutOwnPrice_ReturnsNull()
    {
        var station = await SeedStationAsync(null);
        await SeedAsync(ZonePrice(stateId, FuelType.MagnaId, 22m, LoadDay));

        Assert.Null(await GetAsync(station, FuelType.MagnaId, LoadDay));
    }

    [Fact]
    public async Task ADifferentFuelDoesNotCount()
    {
        var station = await SeedStationAsync(stateId);
        await SeedAsync(
            StationPrice(station, FuelType.PremiumId, 27m, LoadDay.AddDays(-1)),
            ZonePrice(stateId, FuelType.DieselId, 26m, LoadDay));

        Assert.Null(await GetAsync(station, FuelType.MagnaId, LoadDay));
    }

    [Fact]
    public async Task AnotherStationsPriceDoesNotCount()
    {
        var station = await SeedStationAsync(stateId);
        var other = await SeedStationAsync(stateId);
        await SeedAsync(StationPrice(other, FuelType.MagnaId, 25m, LoadDay.AddDays(-1)));

        Assert.Null(await GetAsync(station, FuelType.MagnaId, LoadDay));
    }

    private async Task<PriceReference?> GetAsync(Guid stationId, Guid fuelTypeId, DateOnly date)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PriceLookup>()
            .GetReferenceAsync(stationId, fuelTypeId, date, CancellationToken.None);
    }

    private async Task<Guid> SeedStationAsync(Guid? state)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var station = new FuelStation
        {
            Id = Guid.NewGuid(),
            Name = "ESTACION " + Guid.NewGuid().ToString("N")[..6],
            StateId = state,
            Origin = FuelStationOrigin.Manual,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = "tests",
        };
        db.Add(station);
        await db.SaveChangesAsync();
        return station.Id;
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }

    private static FuelPrice StationPrice(Guid stationId, Guid fuelTypeId, decimal price, DateOnly day, TimeOnly? at = null) => new()
    {
        Id = Guid.NewGuid(),
        FuelStationId = stationId,
        FuelTypeId = fuelTypeId,
        Price = price,
        EffectiveAt = MexicoTime.EndOfDay(day.AddDays(-1)) + (at ?? new TimeOnly(8, 0)).ToTimeSpan(),
    };

    private static ReferencePrice ZonePrice(Guid state, Guid fuelTypeId, decimal price, DateOnly cutoff) => new()
    {
        Id = Guid.NewGuid(),
        StateId = state,
        FuelTypeId = fuelTypeId,
        CutoffDate = cutoff,
        Price = price,
        StationCount = 3,
        Origin = ReferencePriceOrigin.CneCalculated,
    };
}