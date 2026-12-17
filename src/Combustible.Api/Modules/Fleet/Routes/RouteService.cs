using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Locations;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Routes;

public class RouteService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string DuplicateNameMessage = "Ya existe una ruta con ese nombre en la empresa.";
    public const string DuplicatePairMessage = "Ya existe una ruta con ese origen y destino.";
    public const string SameLocationMessage = "El origen y el destino no pueden ser iguales.";
    public const string MissingLocationMessage = "La ubicación no existe.";
    public const string InactiveLocationMessage = "La ubicación está inactiva.";

    private const int MaxPageSize = 100;
    private const int MaxNameLength = 100;
    private const int MaxEstimatedMinutes = 14400;
    private const decimal MaxDistanceKm = 99999.99m;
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

        return new PagedResponse<RouteResponse>(routes, page, pageSize, total);
    }

    public async Task<Outcome<RouteResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var route = await Joined()
            .Where(x => x.Route.Id == id)
            .Select(ToRow)
            .FirstOrDefaultAsync(cancellationToken);
        return route is null ? NotFound(id) : Outcome<RouteResponse>.Ok(route);
    }

    public async Task<Outcome<RouteResponse>> CreateAsync(
        SaveRouteRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request, out var data);
        var places = await ResolveLocationsAsync(data, previous: null, errors, cancellationToken);
        await CheckUniquenessAsync(data, places, excludedId: null, errors, cancellationToken);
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
            DistanceKm = data.DistanceKm,
            EstimatedMinutes = data.EstimatedMinutes,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(route);
        return await SaveAsync(route, places, Outcome<RouteResponse>.Created, cancellationToken);
    }

    public async Task<Outcome<RouteResponse>> UpdateAsync(
        Guid id,
        SaveRouteRequest request,
        CancellationToken cancellationToken)
    {
        var route = await db.Set<FleetRoute>().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (route is null)
        {
            return NotFound(id);
        }

        var errors = Validate(request, out var data);
        var places = await ResolveLocationsAsync(data, route, errors, cancellationToken);
        await CheckUniquenessAsync(data, places, id, errors, cancellationToken);
        if (errors.Any)
        {
            return Outcome<RouteResponse>.Invalid(errors.ToDictionary());
        }

        route.Name = places!.NameFor(data.Name);
        route.OriginId = places.Origin.Id;
        route.DestinationId = places.Destination.Id;
        route.DistanceKm = data.DistanceKm;
        route.EstimatedMinutes = data.EstimatedMinutes;
        route.UpdatedAt = timeProvider.GetUtcNow();
        route.UpdatedBy = currentUser.Name;
        return await SaveAsync(route, places, Outcome<RouteResponse>.Ok, cancellationToken);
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
        x.Route.IsActive);

    private IQueryable<RouteRow> Joined() =>
        from route in db.Set<FleetRoute>().AsNoTracking()
        join origin in db.Set<Location>().AsNoTracking() on route.OriginId equals origin.Id
        join destination in db.Set<Location>().AsNoTracking() on route.DestinationId equals destination.Id
        select new RouteRow { Route = route, Origin = origin, Destination = destination };

    private async Task<Outcome<RouteResponse>> SaveAsync(
        FleetRoute route,
        RoutePlaces places,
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

        return success(ToResponse(route, places.Origin.Name, places.Destination.Name));
    }

    /// <summary>Loads origin and destination; reports missing ones and inactive ones (only if new or changed).</summary>
    private async Task<RoutePlaces?> ResolveLocationsAsync(
        RouteData data,
        FleetRoute? previous,
        Errors errors,
        CancellationToken cancellationToken)
    {
        var ids = new[] { data.OriginId, data.DestinationId }.OfType<Guid>().Distinct().ToList();
        var found = await db.Set<Location>().AsNoTracking()
            .Where(l => ids.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var origin = CheckLocation("originId", data.OriginId, previous?.OriginId, found, errors);
        var destination = CheckLocation("destinationId", data.DestinationId, previous?.DestinationId, found, errors);
        if (origin is null || destination is null)
        {
            return null;
        }

        if (origin.Id == destination.Id)
        {
            errors.Add("destinationId", SameLocationMessage);
        }

        return new RoutePlaces(origin, destination);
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

        if (await db.Set<FleetRoute>().AsNoTracking().AnyAsync(
                r => r.OriginId == places.Origin.Id && r.DestinationId == places.Destination.Id && r.Id != excludedId,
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
        if (request.DistanceKm is not { } km)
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

        data = new RouteData(
            name,
            request.OriginId == Guid.Empty ? null : request.OriginId,
            request.DestinationId == Guid.Empty ? null : request.DestinationId,
            distance,
            request.EstimatedMinutes);
        return errors;
    }

    private static Outcome<RouteResponse> NotFound(Guid id) =>
        Outcome<RouteResponse>.NotFound($"No existe la ruta '{id}'.");

    private static RouteResponse ToResponse(FleetRoute route, string originName, string destinationName) => new(
        route.Id,
        route.Name,
        route.OriginId,
        originName,
        route.DestinationId,
        destinationName,
        route.DistanceKm,
        route.EstimatedMinutes,
        route.IsActive);

    private sealed class RouteRow
    {
        public required FleetRoute Route { get; init; }

        public required Location Origin { get; init; }

        public required Location Destination { get; init; }
    }

    private sealed record RouteData(string Name, Guid? OriginId, Guid? DestinationId, decimal DistanceKm, int? EstimatedMinutes);

    private sealed record RoutePlaces(Location Origin, Location Destination)
    {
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