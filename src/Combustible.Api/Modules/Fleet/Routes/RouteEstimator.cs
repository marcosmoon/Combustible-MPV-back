using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.RouteProvider;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.StationsAndPrices.Lookup;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Routes;

public sealed record CalculatedLeg(decimal DistanceKm, int Minutes, decimal? TollAmount, RouteDataSource TollSource);

/// <summary>Planned route before the trip: legs and tolls from the provider, fuel from the vehicle and the price.</summary>
public class RouteEstimator(
    AppDbContext db,
    IRouteProvider provider,
    CompanySettingsService companySettings,
    VehicleSpecsService vehicleSpecs,
    PriceLookup priceLookup,
    TimeProvider timeProvider)
{
    public const int MaxStops = 20;
    public const string TooManyStopsMessage = "Una ruta admite hasta 20 paradas.";
    public const string MissingCoordinatesMessage = "Sin coordenadas: busca la dirección de {0} en Ubicaciones.";

    public async Task<bool> AvoidsTollsAsync(Guid companyId, CancellationToken cancellationToken) =>
        !(await companySettings.GetAsync(companyId, cancellationToken)).AllowTollRoads;

    public async Task<(IReadOnlyList<CalculatedLeg>? Legs, string? Error)> CalculateAsync(
        IReadOnlyList<Location> path,
        bool avoidTolls,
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
            var legs = await provider.ComputeAsync(points, avoidTolls, cancellationToken);
            return (legs.Select(l => new CalculatedLeg(
                l.DistanceKm,
                l.Minutes,
                l.TollAmount,
                l.TollAmount is null ? RouteDataSource.Unknown : RouteDataSource.Provider)).ToList(), null);
        }
        catch (RouteProviderException ex)
        {
            return (null, ex.Message);
        }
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

        var (legs, error) = await CalculateAsync(path, await AvoidsTollsAsync(companyId, cancellationToken), cancellationToken);
        if (legs is null)
        {
            return Invalid("calculate", error!);
        }

        var distance = legs.Sum(l => l.DistanceKm);
        return Outcome<RoutePreviewResponse>.Ok(new RoutePreviewResponse(
            distance,
            legs.Sum(l => l.Minutes),
            legs.Any(l => l.TollAmount is null) ? null : legs.Sum(l => l.TollAmount),
            legs.Select((l, i) => new RouteLegResponse(path[i].Name, path[i + 1].Name, l.DistanceKm, l.Minutes, l.TollAmount, l.TollSource)).ToList(),
            vehicle is null ? null : await EstimateFuelAsync(vehicle, distance, path[0].State, companyId, cancellationToken)));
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