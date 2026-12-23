using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Lookup;

/// <summary>A station next to a path. <paramref name="Km"/> is how far from the start of the path it is.</summary>
public sealed record RouteStation(Guid Id, string Name, decimal Latitude, decimal Longitude, decimal Km, decimal? Price);

/// <summary>Public read of the stations along a route.</summary>
public class RouteStationLookup(AppDbContext db)
{
    private const double MaxMeters = 300;
    private const decimal BoxMargin = 0.005m;
    private const int MaxStations = 60;

    public async Task<IReadOnlyList<RouteStation>> FindAsync(
        IReadOnlyList<string> polylines,
        Guid fuelTypeId,
        CancellationToken cancellationToken)
    {
        var path = polylines.SelectMany(RouteGeometry.Decode).ToList();
        if (path.Count < 2)
        {
            return [];
        }

        var south = (decimal)path.Min(p => p.Latitude) - BoxMargin;
        var north = (decimal)path.Max(p => p.Latitude) + BoxMargin;
        var west = (decimal)path.Min(p => p.Longitude) - BoxMargin;
        var east = (decimal)path.Max(p => p.Longitude) + BoxMargin;
        var candidates = await db.Set<FuelStation>().AsNoTracking()
            .Where(s => s.Latitude >= south && s.Latitude <= north && s.Longitude >= west && s.Longitude <= east)
            .Select(s => new { s.Id, s.Name, Latitude = s.Latitude!.Value, Longitude = s.Longitude!.Value })
            .ToListAsync(cancellationToken);

        var near = candidates
            .Select(s => (Station: s, Position: RouteGeometry.Closest(path, new GeoCoordinate((double)s.Latitude, (double)s.Longitude))))
            .Where(x => x.Position.Distance <= MaxMeters)
            .OrderBy(x => x.Position.Along)
            .ToList();
        // A long route keeps stations spread over all of it, not only the first ones.
        var step = Math.Max(1, (int)Math.Ceiling(near.Count / (double)MaxStations));
        near = near.Where((_, i) => i % step == 0).ToList();

        var ids = near.Select(x => x.Station.Id).ToList();
        var prices = await db.Set<FuelStation>().AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new
            {
                s.Id,
                Price = db.Set<FuelPrice>()
                    .Where(p => p.FuelStationId == s.Id && p.FuelTypeId == fuelTypeId)
                    .OrderByDescending(p => p.EffectiveAt)
                    .Select(p => (decimal?)p.Price)
                    .FirstOrDefault(),
            })
            .ToDictionaryAsync(x => x.Id, x => x.Price, cancellationToken);

        return near.Select(x => new RouteStation(
            x.Station.Id,
            x.Station.Name,
            x.Station.Latitude,
            x.Station.Longitude,
            Math.Round((decimal)x.Position.Along / 1000, 1),
            prices.GetValueOrDefault(x.Station.Id))).ToList();
    }
}