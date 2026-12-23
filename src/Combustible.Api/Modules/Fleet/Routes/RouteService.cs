using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.RouteProvider;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Routes;

public class RouteService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, RouteEstimator estimator)
{
    public const string DuplicateNameMessage = "Ya existe una ruta con ese nombre en la empresa.";
    public const string DuplicatePairMessage = "Ya existe una ruta con ese origen y destino.";
    public const string SameLocationMessage = "El origen y el destino no pueden ser iguales.";
    public const string MissingLocationMessage = "La ubicación no existe.";
    public const string InactiveLocationMessage = "La ubicación está inactiva.";
    public const string RepeatedStopMessage = "Hay dos lugares iguales seguidos en el recorrido.";

    private const int MaxPageSize = 100;
    private const int MaxNameLength = 100;
    private const int MaxEstimatedMinutes = 14400;
    private const decimal MaxDistanceKm = 99999.99m;
    private const decimal MaxTollAmount = 99999.99m;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<PagedResponse<RouteResponse>> ListAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = Joined();
        if (search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(x => x.Route.Name.Contains(term) || x.Origin.Name.Contains(term) || x.Destination.Name.Contains(term));
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var routes = await query
            .OrderBy(x => x.Route.Name).ThenBy(x => x.Route.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToRow)
            .ToListAsync(cancellationToken);

        return new PagedResponse<RouteResponse>(await WithPathAsync(routes, cancellationToken), page, pageSize, total);
    }

    public async Task<Outcome<RouteResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var route = await Joined()
            .Where(x => x.Route.Id == id)
            .Select(ToRow)
            .FirstOrDefaultAsync(cancellationToken);
        return route is null
            ? NotFound(id)
            : Outcome<RouteResponse>.Ok((await WithPathAsync([route], cancellationToken))[0]);
    }

    public async Task<Outcome<RouteResponse>> CreateAsync(
        SaveRouteRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request, out var data);
        var places = await ResolveLocationsAsync(data, previous: null, previousStops: [], errors, cancellationToken);
        await CheckUniquenessAsync(data, places, excludedId: null, errors, cancellationToken);
        var avoidTolls = await estimator.AvoidsTollsAsync(companyId, cancellationToken);
        var calculation = await CalculateAsync(data, places, avoidTolls, previous: null, errors, cancellationToken);
        if (errors.Any)
        {
            return Outcome<RouteResponse>.Invalid(errors.ToDictionary());
        }

        var route = new FleetRoute
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = places!.NameFor(data.Name),
            OriginId = places.Origin.Id,
            DestinationId = places.Destination.Id,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(route);
        AddPath(route, places, data, calculation, avoidTolls);
        return await SaveAsync(route.Id, Outcome<RouteResponse>.Created, cancellationToken);
    }

    public async Task<Outcome<RouteResponse>> UpdateAsync(
        Guid id,
        SaveRouteRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var route = await db.Set<FleetRoute>().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return NotFound(id);
        }

        var errors = Validate(request, out var data);
        var stops = await db.Set<RouteStop>().Where(s => s.RouteId == id).ToListAsync(cancellationToken);
        var legs = await db.Set<RouteLeg>().Where(l => l.RouteId == id).OrderBy(l => l.Order).ToListAsync(cancellationToken);
        var places = await ResolveLocationsAsync(data, route, stops.Select(s => s.LocationId).ToList(), errors, cancellationToken);
        await CheckUniquenessAsync(data, places, id, errors, cancellationToken);
        var avoidTolls = await estimator.AvoidsTollsAsync(companyId, cancellationToken);
        var calculation = await CalculateAsync(data, places, avoidTolls, (route, legs), errors, cancellationToken);
        if (errors.Any)
        {
            return Outcome<RouteResponse>.Invalid(errors.ToDictionary());
        }

        route.Name = places!.NameFor(data.Name);
        route.OriginId = places.Origin.Id;
        route.DestinationId = places.Destination.Id;
        route.UpdatedAt = timeProvider.GetUtcNow();
        route.UpdatedBy = currentUser.Name;
        // Old rows go first so the new ones do not collide with the (route, order) unique indexes.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.RemoveRange(stops);
        db.RemoveRange(legs);
        var removed = await SaveAsync(id, Outcome<RouteResponse>.Ok, cancellationToken);
        if (removed.Status != OutcomeStatus.Ok)
        {
            return removed;
        }

        AddPath(route, places, data, calculation, avoidTolls);
        var outcome = await SaveAsync(id, Outcome<RouteResponse>.Ok, cancellationToken);
        if (outcome.Status == OutcomeStatus.Ok)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return outcome;
    }

    public async Task<Outcome<RouteResponse>> SetStatusAsync(
        Guid id,
        SetRouteStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Active is not { } active)
        {
            return Outcome<RouteResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["active"] = ["El estado de la ruta es obligatorio."],
            });
        }

        var route = await db.Set<FleetRoute>().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return NotFound(id);
        }

        route.IsActive = active;
        route.UpdatedAt = timeProvider.GetUtcNow();
        route.UpdatedBy = currentUser.Name;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<RouteRow, RouteResponse>> ToRow = x => new RouteResponse(
        x.Route.Id,
        x.Route.Name,
        x.Route.OriginId,
        x.Origin.Name,
        x.Route.DestinationId,
        x.Destination.Name,
        x.Route.DistanceKm,
        x.Route.EstimatedMinutes,
        x.Route.IsActive,
        x.Route.DistanceSource,
        x.Route.TollAmount,
        x.Route.CalculatedAt,
        new List<RouteStopResponse>(),
        new List<RouteLegResponse>());

    private async Task<IReadOnlyList<RouteResponse>> WithPathAsync(List<RouteResponse> routes, CancellationToken cancellationToken)
    {
        var ids = routes.Select(r => r.Id).ToList();
        var stops = await (
            from stop in db.Set<RouteStop>().AsNoTracking()
            join location in db.Set<Location>().AsNoTracking() on stop.LocationId equals location.Id
            where ids.Contains(stop.RouteId)
            orderby stop.Order
            select new { stop.RouteId, stop.LocationId, location.Name, stop.Overnight })
            .ToListAsync(cancellationToken);
        var legs = await (
            from leg in db.Set<RouteLeg>().AsNoTracking()
            join origin in db.Set<Location>().AsNoTracking() on leg.FromLocationId equals origin.Id
            join destination in db.Set<Location>().AsNoTracking() on leg.ToLocationId equals destination.Id
            where ids.Contains(leg.RouteId)
            orderby leg.Order
            select new { Leg = leg, From = origin.Name, To = destination.Name })
            .ToListAsync(cancellationToken);

        return routes.Select(route => route with
        {
            Stops = stops.Where(s => s.RouteId == route.Id)
                .Select(s => new RouteStopResponse(s.LocationId, s.Name, s.Overnight))
                .ToList(),
            Legs = legs.Where(l => l.Leg.RouteId == route.Id)
                .Select(l => new RouteLegResponse(l.From, l.To, l.Leg.DistanceKm, l.Leg.Minutes, l.Leg.TollAmount, l.Leg.TollSource))
                .ToList(),
        }).ToList();
    }

    /// <summary>
    /// Calls the provider when asked to. A saved calculation is reused when the places (and their data)
    /// and the toll setting did not change, so frequent routes are not recalculated.
    /// </summary>
    private async Task<IReadOnlyList<CalculatedLeg>?> CalculateAsync(
        RouteData data,
        RoutePlaces? places,
        bool avoidTolls,
        (FleetRoute Route, List<RouteLeg> Legs)? previous,
        Errors errors,
        CancellationToken cancellationToken)
    {
        if (!data.Calculate || places is null || errors.Any)
        {
            return null;
        }

        var path = places.Path;
        if (previous is var (route, legs)
            && route.DistanceSource == RouteDataSource.Provider
            && route.AvoidedTolls == avoidTolls
            && legs.Count == path.Count - 1
            // An edited location may have new coordinates.
            // Choosing another way of a leg asks the provider again.
            && legs.Select((leg, i) => data.LegDistances.ElementAtOrDefault(i) is not { } km || km == leg.DistanceKm).All(same => same)
            && path.All(l => l.UpdatedAt is null || l.UpdatedAt <= route.CalculatedAt)
            && legs.Select((leg, i) => leg.FromLocationId == path[i].Id && leg.ToLocationId == path[i + 1].Id).All(same => same))
        {
            return legs.Select(l => new CalculatedLeg(l.DistanceKm, l.Minutes, l.TollAmount, l.TollSource)).ToList();
        }

        var (calculated, message) = await estimator.CalculateAsync(path, avoidTolls, data.LegDistances, cancellationToken);
        if (calculated is null)
        {
            errors.Add("calculate", message!);
        }
        else if (calculated.Sum(l => l.DistanceKm) is <= 0 or > MaxDistanceKm)
        {
            errors.Add("calculate", GoogleRouteProvider.NoRouteMessage);
        }

        return previous is var (_, saved) && calculated is not null ? KeepManualTolls(calculated, saved, path) : calculated;
    }

    /// <summary>A recalculation must not lose the tolls typed for legs whose amount is still unknown.</summary>
    private static List<CalculatedLeg> KeepManualTolls(
        IReadOnlyList<CalculatedLeg> calculated,
        List<RouteLeg> saved,
        IReadOnlyList<Location> path) =>
        calculated.Select((leg, i) =>
            leg.TollAmount is null && saved.FirstOrDefault(s => s.TollSource == RouteDataSource.Manual
                && s.FromLocationId == path[i].Id && s.ToLocationId == path[i + 1].Id) is { } manual
                ? leg with { TollAmount = manual.TollAmount, TollSource = RouteDataSource.Manual }
                : leg).ToList();

    /// <summary>Stores stops and legs and derives the route totals from them.</summary>
    private void AddPath(
        FleetRoute route,
        RoutePlaces places,
        RouteData data,
        IReadOnlyList<CalculatedLeg>? legs,
        bool avoidTolls)
    {
        for (var i = 0; i < places.Stops.Count; i++)
        {
            db.Add(new RouteStop
            {
                Id = Guid.NewGuid(),
                CompanyId = route.CompanyId,
                RouteId = route.Id,
                Order = i + 1,
                LocationId = places.Stops[i].Id,
                Overnight = data.Stops[i].Overnight,
            });
        }

        if (legs is null)
        {
            route.DistanceKm = data.DistanceKm;
            route.EstimatedMinutes = data.EstimatedMinutes;
            route.DistanceSource = RouteDataSource.Manual;
            route.TollAmount = null;
            route.CalculatedAt = null;
            return;
        }

        var path = places.Path;
        var stored = legs.Select((leg, i) =>
        {
            var manual = data.LegTolls.Count > i ? data.LegTolls[i] : null;
            return new RouteLeg
            {
                Id = Guid.NewGuid(),
                CompanyId = route.CompanyId,
                RouteId = route.Id,
                Order = i + 1,
                FromLocationId = path[i].Id,
                ToLocationId = path[i + 1].Id,
                DistanceKm = leg.DistanceKm,
                Minutes = leg.Minutes,
                TollAmount = manual ?? leg.TollAmount,
                TollSource = manual is null ? leg.TollSource : RouteDataSource.Manual,
            };
        }).ToList();
        db.AddRange(stored);

        route.DistanceKm = stored.Sum(l => l.DistanceKm);
        route.EstimatedMinutes = stored.Sum(l => l.Minutes);
        route.DistanceSource = RouteDataSource.Provider;
        route.AvoidedTolls = avoidTolls;
        route.TollAmount = stored.Any(l => l.TollAmount is null) ? null : stored.Sum(l => l.TollAmount);
        route.CalculatedAt = timeProvider.GetUtcNow();
    }

    private IQueryable<RouteRow> Joined() =>
        from route in db.Set<FleetRoute>().AsNoTracking()
        join origin in db.Set<Location>().AsNoTracking() on route.OriginId equals origin.Id
        join destination in db.Set<Location>().AsNoTracking() on route.DestinationId equals destination.Id
        select new RouteRow { Route = route, Origin = origin, Destination = destination };

    private async Task<Outcome<RouteResponse>> SaveAsync(
        Guid id,
        Func<RouteResponse, Outcome<RouteResponse>> success,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<RouteResponse>.Invalid(new Dictionary<string, string[]> { ["name"] = [DuplicateNameMessage] });
        }

        return success((await GetAsync(id, cancellationToken)).Value!);
    }

    /// <summary>Loads origin and destination; reports missing ones and inactive ones (only if new or changed).</summary>
    private async Task<RoutePlaces?> ResolveLocationsAsync(
        RouteData data,
        FleetRoute? previous,
        IReadOnlyList<Guid> previousStops,
        Errors errors,
        CancellationToken cancellationToken)
    {
        var ids = data.Stops.Select(s => (Guid?)s.LocationId).Append(data.OriginId).Append(data.DestinationId)
            .OfType<Guid>().Distinct().ToList();
        var found = await db.Set<Location>().AsNoTracking()
            .Where(l => ids.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var origin = CheckLocation("originId", data.OriginId, previous?.OriginId, found, errors);
        var destination = CheckLocation("destinationId", data.DestinationId, previous?.DestinationId, found, errors);
        var stops = data.Stops
            .Select(s => CheckLocation("stops", s.LocationId, previousStops.Contains(s.LocationId) ? s.LocationId : null, found, errors))
            .ToList();
        if (origin is null || destination is null || stops.Contains(null))
        {
            return null;
        }

        // A route may start and end at the same place only when it goes somewhere in between.
        if (origin.Id == destination.Id && stops.Count == 0)
        {
            errors.Add("destinationId", SameLocationMessage);
        }

        var places = new RoutePlaces(origin, destination, stops.OfType<Location>().ToList());
        if (stops.Count > 0 && places.Path.Zip(places.Path.Skip(1)).Any(pair => pair.First.Id == pair.Second.Id))
        {
            errors.Add("stops", RepeatedStopMessage);
        }

        return places;
    }

    private static Location? CheckLocation(
        string field,
        Guid? id,
        Guid? previousId,
        Dictionary<Guid, Location> found,
        Errors errors)
    {
        if (id is not { } value)
        {
            return null;
        }

        if (!found.TryGetValue(value, out var location))
        {
            errors.Add(field, MissingLocationMessage);
            return null;
        }

        if (!location.IsActive && value != previousId)
        {
            errors.Add(field, InactiveLocationMessage);
        }

        return location;
    }

    private async Task CheckUniquenessAsync(
        RouteData data,
        RoutePlaces? places,
        Guid? excludedId,
        Errors errors,
        CancellationToken cancellationToken)
    {
        if (places is null || errors.Any)
        {
            return;
        }

        // Routes with stops may share origin and destination; only direct routes are unique by pair.
        if (places.Stops.Count == 0 && await db.Set<FleetRoute>().AsNoTracking().AnyAsync(
                r => r.OriginId == places.Origin.Id && r.DestinationId == places.Destination.Id && r.Id != excludedId
                    && !db.Set<RouteStop>().Any(s => s.RouteId == r.Id),
                cancellationToken))
        {
            errors.Add("destinationId", DuplicatePairMessage);
            return;
        }

        if (await db.Set<FleetRoute>().AsNoTracking().AnyAsync(
                r => r.Name == places.NameFor(data.Name) && r.Id != excludedId,
                cancellationToken))
        {
            errors.Add("name", DuplicateNameMessage);
        }
    }

    private static Errors Validate(SaveRouteRequest request, out RouteData data)
    {
        var errors = new Errors();
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length > MaxNameLength)
        {
            errors.Add("name", $"El nombre no puede exceder {MaxNameLength} caracteres.");
        }

        if (request.OriginId is null || request.OriginId == Guid.Empty)
        {
            errors.Add("originId", "El origen es obligatorio.");
        }

        if (request.DestinationId is null || request.DestinationId == Guid.Empty)
        {
            errors.Add("destinationId", "El destino es obligatorio.");
        }

        var distance = 0m;
        if (request.Calculate)
        {
            // The provider gives the distance.
        }
        else if (request.DistanceKm is not { } km)
        {
            errors.Add("distanceKm", "La distancia es obligatoria.");
        }
        else
        {
            distance = Math.Round(km, 2);
            if (distance <= 0 || distance > MaxDistanceKm)
            {
                errors.Add("distanceKm", $"La distancia debe ser mayor que 0 y no exceder {MaxDistanceKm:N2} km.");
            }
        }

        if (request.EstimatedMinutes is { } minutes && (minutes < 1 || minutes > MaxEstimatedMinutes))
        {
            errors.Add("estimatedMinutes", $"El tiempo estimado debe estar entre 1 y {MaxEstimatedMinutes} minutos.");
        }

        var stops = new List<StopData>();
        if (request.Stops is { Count: > RouteEstimator.MaxStops })
        {
            errors.Add("stops", RouteEstimator.TooManyStopsMessage);
        }
        else
        {
            foreach (var stop in request.Stops ?? [])
            {
                if (stop?.LocationId is { } locationId && locationId != Guid.Empty)
                {
                    stops.Add(new StopData(locationId, stop.Overnight));
                }
                else
                {
                    errors.Add("stops", "Elige la ubicación de cada parada.");
                    break;
                }
            }
        }

        if (request.LegTolls?.Any(t => t is < 0 or > MaxTollAmount) == true)
        {
            errors.Add("legTolls", "El importe de casetas no es válido.");
        }

        data = new RouteData(
            name,
            request.OriginId == Guid.Empty ? null : request.OriginId,
            request.DestinationId == Guid.Empty ? null : request.DestinationId,
            distance,
            request.EstimatedMinutes,
            stops,
            request.Calculate,
            request.LegTolls ?? [],
            request.LegDistancesKm ?? []);
        return errors;
    }

    private static Outcome<RouteResponse> NotFound(Guid id) =>
        Outcome<RouteResponse>.NotFound($"No existe la ruta '{id}'.");

    private sealed class RouteRow
    {
        public required FleetRoute Route { get; init; }

        public required Location Origin { get; init; }

        public required Location Destination { get; init; }
    }

    private sealed record RouteData(
        string Name,
        Guid? OriginId,
        Guid? DestinationId,
        decimal DistanceKm,
        int? EstimatedMinutes,
        IReadOnlyList<StopData> Stops,
        bool Calculate,
        IReadOnlyList<decimal?> LegTolls,
        IReadOnlyList<decimal?> LegDistances);

    private sealed record StopData(Guid LocationId, bool Overnight);

    private sealed record RoutePlaces(Location Origin, Location Destination, IReadOnlyList<Location> Stops)
    {
        public IReadOnlyList<Location> Path => [Origin, .. Stops, Destination];

        /// <summary>The given name, or "origin → destination" (cut to the name limit) when blank.</summary>
        public string NameFor(string name)
        {
            if (name.Length > 0)
            {
                return name;
            }

            var generated = $"{Origin.Name} → {Destination.Name}";
            return generated.Length > MaxNameLength ? generated[..MaxNameLength] : generated;
        }
    }

    private sealed class Errors
    {
        private readonly Dictionary<string, List<string>> items = [];

        public bool Any => items.Count > 0;

        public void Add(string field, string message)
        {
            if (!items.TryGetValue(field, out var list))
            {
                items[field] = list = [];
            }

            list.Add(message);
        }

        public IReadOnlyDictionary<string, string[]> ToDictionary() =>
            items.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }
}