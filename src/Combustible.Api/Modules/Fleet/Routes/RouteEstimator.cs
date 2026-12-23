using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.RouteProvider;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.StationsAndPrices.Lookup;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Routes;

public sealed record CalculatedLeg(decimal DistanceKm, int Minutes, decimal? TollAmount, RouteDataSource TollSource, string? Polyline = null);

/// <summary>Planned route before the trip: legs and tolls from the provider, fuel from the vehicle and the price.</summary>
public class RouteEstimator(
    AppDbContext db,
    IRouteProvider provider,
    CompanySettingsService companySettings,
    VehicleSpecsService vehicleSpecs,
    PriceLookup priceLookup,
    RouteStationLookup stationLookup,
    TimeProvider timeProvider)
{
    public const int MaxStops = 20;
    private const decimal SameWayKm = 0.05m;
    public const string TooManyStopsMessage = "Una ruta admite hasta 20 paradas.";
    public const string MissingCoordinatesMessage = "Sin coordenadas: busca la dirección de {0} en Ubicaciones.";

    public async Task<bool> AvoidsTollsAsync(Guid companyId, CancellationToken cancellationToken) =>
        !(await companySettings.GetAsync(companyId, cancellationToken)).AllowTollRoads;

    public async Task<(IReadOnlyList<CalculatedLeg>? Legs, string? Error)> CalculateAsync(
        IReadOnlyList<Location> path,
        bool avoidTolls,
        IReadOnlyList<decimal?> chosenKm,
        CancellationToken cancellationToken)
    {
        var missing = path.FirstOrDefault(l => l.Latitude is null || l.Longitude is null);
        if (missing is not null)
        {
            return (null, string.Format(MissingCoordinatesMessage, missing.Name));
        }

        try
        {
            var points = path.Select(l => new GeoPoint(l.Latitude!.Value, l.Longitude!.Value)).ToList();
            var legs = (await provider.ComputeAsync(points, avoidTolls, cancellationToken)).ToList();
            for (var i = 0; i < legs.Count && i < chosenKm.Count; i++)
            {
                // The provider gives alternatives no identity: the closest length is the chosen way.
                if (chosenKm[i] is { } km && Math.Abs(legs[i].DistanceKm - km) > SameWayKm)
                {
                    var ways = await provider.ComputeAlternativesAsync(points[i], points[i + 1], avoidTolls, cancellationToken);
                    legs[i] = ways.MinBy(w => Math.Abs(w.DistanceKm - km))!;
                }
            }

            return (legs.Select(ToCalculated).ToList(), null);
        }
        catch (RouteProviderException ex)
        {
            return (null, ex.Message);
        }
    }

    private static CalculatedLeg ToCalculated(ProviderLeg leg) => new(
        leg.DistanceKm,
        leg.Minutes,
        leg.TollAmount,
        leg.TollAmount is null ? RouteDataSource.Unknown : RouteDataSource.Provider,
        leg.Polyline);

    /// <summary>The ways between two locations, for the user to choose one.</summary>
    public async Task<Outcome<IReadOnlyList<RouteLegResponse>>> AlternativesAsync(
        AlternativesRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var found = await db.Set<Location>().AsNoTracking()
            .Where(l => l.Id == request.OriginId || l.Id == request.DestinationId)
            .ToListAsync(cancellationToken);
        var from = found.FirstOrDefault(l => l.Id == request.OriginId);
        var to = found.FirstOrDefault(l => l.Id == request.DestinationId);
        if (from is null || to is null || from.Id == to.Id)
        {
            return Invalid(RouteService.MissingLocationMessage);
        }

        var missing = new[] { from, to }.FirstOrDefault(l => l.Latitude is null || l.Longitude is null);
        if (missing is not null)
        {
            return Invalid(string.Format(MissingCoordinatesMessage, missing.Name));
        }

        try
        {
            var ways = await provider.ComputeAlternativesAsync(
                new GeoPoint(from.Latitude!.Value, from.Longitude!.Value),
                new GeoPoint(to.Latitude!.Value, to.Longitude!.Value),
                await AvoidsTollsAsync(companyId, cancellationToken),
                cancellationToken);
            return Outcome<IReadOnlyList<RouteLegResponse>>.Ok(ways.Select(ToCalculated)
                .Select(l => new RouteLegResponse(from.Name, to.Name, l.DistanceKm, l.Minutes, l.TollAmount, l.TollSource, l.Polyline))
                .ToList());
        }
        catch (RouteProviderException ex)
        {
            return Invalid(ex.Message);
        }

        static Outcome<IReadOnlyList<RouteLegResponse>> Invalid(string message) =>
            Outcome<IReadOnlyList<RouteLegResponse>>.Invalid(new Dictionary<string, string[]> { ["calculate"] = [message] });
    }

    public async Task<Outcome<RoutePreviewResponse>> PreviewAsync(
        RoutePreviewRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        if (request.Stops is { Count: > MaxStops })
        {
            return Invalid("stops", TooManyStopsMessage);
        }

        var ids = (request.Stops ?? []).Select(s => s?.LocationId)
            .Prepend(request.OriginId)
            .Append(request.DestinationId)
            .ToList();
        if (ids.Any(id => id is null))
        {
            return Invalid("originId", "Elige el origen, el destino y cada parada.");
        }

        var known = ids.OfType<Guid>().ToList();
        var found = await db.Set<Location>().AsNoTracking()
            .Where(l => known.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, cancellationToken);
        if (known.Any(id => !found.ContainsKey(id)))
        {
            return Invalid("originId", RouteService.MissingLocationMessage);
        }

        var path = known.Select(id => found[id]).ToList();
        if (path.Zip(path.Skip(1)).Any(pair => pair.First.Id == pair.Second.Id))
        {
            return Invalid("stops", RouteService.RepeatedStopMessage);
        }

        var vehicle = request.VehicleId is { } vehicleId ? await vehicleSpecs.GetAsync(vehicleId, cancellationToken) : null;
        if (request.VehicleId is not null && vehicle is null)
        {
            return Invalid("vehicleId", "El vehículo no existe.");
        }

        var (legs, error) = await CalculateAsync(
            path,
            await AvoidsTollsAsync(companyId, cancellationToken),
            request.LegDistancesKm ?? [],
            cancellationToken);
        if (legs is null)
        {
            return Invalid("calculate", error!);
        }

        var distance = legs.Sum(l => l.DistanceKm);
        return Outcome<RoutePreviewResponse>.Ok(new RoutePreviewResponse(
            distance,
            legs.Sum(l => l.Minutes),
            legs.Any(l => l.TollAmount is null) ? null : legs.Sum(l => l.TollAmount),
            legs.Select((l, i) => new RouteLegResponse(path[i].Name, path[i + 1].Name, l.DistanceKm, l.Minutes, l.TollAmount, l.TollSource, l.Polyline)).ToList(),
            vehicle is null ? null : await EstimateFuelAsync(vehicle, distance, path[0].State, companyId, cancellationToken),
            await stationLookup.FindAsync(
                legs.Select(l => l.Polyline).OfType<string>().ToList(),
                vehicle?.FuelTypeId ?? FuelType.MagnaId,
                cancellationToken)));
    }

    /// <summary>
    /// Stops ordered by always going to the closest pending one, in a straight line: a quick suggestion that
    /// does not spend provider calls. Stops without coordinates keep their order at the end.
    /// </summary>
    public async Task<SortStopsResponse> SortStopsAsync(SortStopsRequest request, CancellationToken cancellationToken)
    {
        var stopIds = (request.StopIds ?? []).Take(MaxStops).ToList();
        var ids = stopIds.Append(request.OriginId ?? Guid.Empty).ToList();
        var found = await db.Set<Location>().AsNoTracking()
            .Where(l => ids.Contains(l.Id) && l.Latitude != null && l.Longitude != null)
            .ToDictionaryAsync(l => l.Id, cancellationToken);
        if (request.OriginId is not { } originId || !found.TryGetValue(originId, out var current))
        {
            return new SortStopsResponse(stopIds);
        }

        var pending = stopIds.Where(found.ContainsKey).ToList();
        var sorted = new List<Guid>();
        while (pending.Count > 0)
        {
            var from = new GeoCoordinate((double)current.Latitude!, (double)current.Longitude!);
            var next = pending.MinBy(id => RouteGeometry.Closest(
                [from, from],
                new GeoCoordinate((double)found[id].Latitude!, (double)found[id].Longitude!)).Distance);
            // A repeated stop is the same place: all of its visits stay together.
            sorted.AddRange(pending.Where(id => id == next));
            pending.RemoveAll(id => id == next);
            current = found[next];
        }

        sorted.AddRange(stopIds.Where(id => !found.ContainsKey(id)));
        return new SortStopsResponse(sorted);
    }

    private async Task<FuelEstimateResponse> EstimateFuelAsync(
        VehicleSpecs vehicle,
        decimal distanceKm,
        string? originState,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var price = (await companySettings.GetAsync(companyId, cancellationToken)).FixedPricePerLiter;
        var origin = price is null ? (FuelPriceOrigin?)null : FuelPriceOrigin.CompanyFixed;
        if (price is null && originState is not null)
        {
            var today = DateOnly.FromDateTime(MexicoTime.ToLocal(timeProvider.GetUtcNow()));
            price = await priceLookup.GetZonePriceAsync(originState, vehicle.FuelTypeId, today, cancellationToken);
            origin = price is null ? null : FuelPriceOrigin.Zone;
        }

        var liters = distanceKm / vehicle.CombinedKmPerLiter;
        return new FuelEstimateResponse(
            vehicle.CombinedKmPerLiter,
            Math.Round(liters, 2),
            price,
            origin,
            price is { } perLiter ? Math.Round(liters * perLiter, 2) : null);
    }

    private static Outcome<RoutePreviewResponse> Invalid(string field, string message) =>
        Outcome<RoutePreviewResponse>.Invalid(new Dictionary<string, string[]> { [field] = [message] });
}