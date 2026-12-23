using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Lookup;

public enum PriceReferenceOrigin
{
    Station,
    Zone,
}

/// <summary>
/// The price a load is compared against. <paramref name="AsOf"/> is the moment the station started
/// charging it (Mexico City date) or the cutoff date of the zone reference.
/// <paramref name="PreviousPrice"/> is the one in force before that date started, when there was one.
/// </summary>
public sealed record PriceReference(decimal Price, PriceReferenceOrigin Origin, DateOnly AsOf, string? ZoneName, decimal? PreviousPrice = null);

/// <summary>Public read of the reference price of a fuel at a station on a date, used by the fuel load controls.</summary>
public class PriceLookup(AppDbContext db)
{
    /// <summary>Zone reference of the state with that name on the latest cutoff on or before <paramref name="date"/>.</summary>
    public async Task<decimal?> GetZonePriceAsync(
        string stateName,
        Guid fuelTypeId,
        DateOnly date,
        CancellationToken cancellationToken) =>
        await (
            from price in db.Set<ReferencePrice>().AsNoTracking()
            join state in db.States.AsNoTracking() on price.StateId equals state.Id
            where state.Name == stateName && price.FuelTypeId == fuelTypeId && price.CutoffDate <= date
            orderby price.CutoffDate descending
            select (decimal?)price.Price)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The latest CNE price of the station published on or before <paramref name="date"/>; when the
    /// station has none, the zone (state) reference of the latest cutoff on or before that date.
    /// Null when neither exists.
    /// </summary>
    public async Task<PriceReference?> GetReferenceAsync(
        Guid stationId,
        Guid fuelTypeId,
        DateOnly date,
        CancellationToken cancellationToken)
    {
        var before = MexicoTime.EndOfDay(date);
        var stationPrice = await db.Set<FuelPrice>()
            .AsNoTracking()
            .Where(p => p.FuelStationId == stationId && p.FuelTypeId == fuelTypeId && p.EffectiveAt < before)
            .OrderByDescending(p => p.EffectiveAt)
            .Select(p => new { p.Price, p.EffectiveAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (stationPrice is not null)
        {
            var startOfDay = MexicoTime.EndOfDay(date.AddDays(-1));
            var previous = await db.Set<FuelPrice>()
                .AsNoTracking()
                .Where(p => p.FuelStationId == stationId && p.FuelTypeId == fuelTypeId && p.EffectiveAt < startOfDay)
                .OrderByDescending(p => p.EffectiveAt)
                .Select(p => (decimal?)p.Price)
                .FirstOrDefaultAsync(cancellationToken);
            return new PriceReference(
                stationPrice.Price,
                PriceReferenceOrigin.Station,
                DateOnly.FromDateTime(MexicoTime.ToLocal(stationPrice.EffectiveAt)),
                null,
                previous);
        }

        var stateId = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == stationId)
            .Select(s => s.StateId)
            .SingleOrDefaultAsync(cancellationToken);
        if (stateId is null)
        {
            return null;
        }

        var zonePrice = await db.Set<ReferencePrice>()
            .AsNoTracking()
            .Where(r => r.StateId == stateId && r.FuelTypeId == fuelTypeId && r.CutoffDate <= date)
            .OrderByDescending(r => r.CutoffDate)
            .Select(r => new { r.Price, r.CutoffDate, ZoneName = db.States.Where(s => s.Id == r.StateId).Select(s => s.Name).First() })
            .FirstOrDefaultAsync(cancellationToken);
        if (zonePrice is null)
        {
            return null;
        }

        var previousZonePrice = await db.Set<ReferencePrice>()
            .AsNoTracking()
            .Where(r => r.StateId == stateId && r.FuelTypeId == fuelTypeId && r.CutoffDate < date)
            .OrderByDescending(r => r.CutoffDate)
            .Select(r => (decimal?)r.Price)
            .FirstOrDefaultAsync(cancellationToken);
        return new PriceReference(zonePrice.Price, PriceReferenceOrigin.Zone, zonePrice.CutoffDate, zonePrice.ZoneName, previousZonePrice);
    }
}