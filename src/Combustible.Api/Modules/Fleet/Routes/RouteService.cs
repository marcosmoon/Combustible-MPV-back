using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Routes;

public class RouteService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string DuplicateNameMessage = "Ya existe una ruta con ese nombre en la empresa.";

    private const int MaxPageSize = 100;
    private const int MaxNameLength = 100;
    private const int MaxPlaceLength = 150;
    private const decimal MaxDistanceKm = 99999.99m;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<PagedResponse<RouteResponse>> ListAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.Set<FleetRoute>().AsNoTracking();
        if (search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(r => r.Name.Contains(term) || r.Origin.Contains(term) || r.Destination.Contains(term));
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var routes = await query
            .OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<RouteResponse>(routes.Select(ToResponse).ToList(), page, pageSize, total);
    }

    public async Task<Outcome<RouteResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var route = await db.Set<FleetRoute>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        return route is null ? NotFound(id) : Outcome<RouteResponse>.Ok(ToResponse(route));
    }

    public async Task<Outcome<RouteResponse>> CreateAsync(
        SaveRouteRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request, out var data);
        if (!errors.Any && await NameExistsAsync(data.Name, excludedId: null, cancellationToken))
        {
            errors.Add("name", DuplicateNameMessage);
        }

        if (errors.Any)
        {
            return Outcome<RouteResponse>.Invalid(errors.ToDictionary());
        }

        var route = new FleetRoute
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = data.Name,
            Origin = data.Origin,
            Destination = data.Destination,
            DistanceKm = data.DistanceKm,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(route);
        return await SaveAsync(route, Outcome<RouteResponse>.Created, cancellationToken);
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
        if (!errors.Any && await NameExistsAsync(data.Name, id, cancellationToken))
        {
            errors.Add("name", DuplicateNameMessage);
        }

        if (errors.Any)
        {
            return Outcome<RouteResponse>.Invalid(errors.ToDictionary());
        }

        route.Name = data.Name;
        route.Origin = data.Origin;
        route.Destination = data.Destination;
        route.DistanceKm = data.DistanceKm;
        route.UpdatedAt = timeProvider.GetUtcNow();
        route.UpdatedBy = currentUser.Name;
        return await SaveAsync(route, Outcome<RouteResponse>.Ok, cancellationToken);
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
        return Outcome<RouteResponse>.Ok(ToResponse(route));
    }

    private async Task<Outcome<RouteResponse>> SaveAsync(
        FleetRoute route,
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

        return success(ToResponse(route));
    }

    private Task<bool> NameExistsAsync(string name, Guid? excludedId, CancellationToken cancellationToken) =>
        db.Set<FleetRoute>().AsNoTracking().AnyAsync(r => r.Name == name && r.Id != excludedId, cancellationToken);

    private static Errors Validate(SaveRouteRequest request, out RouteData data)
    {
        var errors = new Errors();
        var name = request.Name?.Trim() ?? string.Empty;
        var origin = request.Origin?.Trim() ?? string.Empty;
        var destination = request.Destination?.Trim() ?? string.Empty;
        ValidateText("name", "El nombre", name, MaxNameLength, errors);
        ValidateText("origin", "El origen", origin, MaxPlaceLength, errors);
        ValidateText("destination", "El destino", destination, MaxPlaceLength, errors);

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

        data = new RouteData(name, origin, destination, distance);
        return errors;
    }

    private static void ValidateText(string field, string label, string value, int maxLength, Errors errors)
    {
        if (value.Length == 0)
        {
            errors.Add(field, $"{label} es obligatorio.");
        }
        else if (value.Length > maxLength)
        {
            errors.Add(field, $"{label} no puede exceder {maxLength} caracteres.");
        }
    }

    private static Outcome<RouteResponse> NotFound(Guid id) =>
        Outcome<RouteResponse>.NotFound($"No existe la ruta '{id}'.");

    private static RouteResponse ToResponse(FleetRoute route) => new(
        route.Id,
        route.Name,
        route.Origin,
        route.Destination,
        route.DistanceKm,
        route.IsActive);

    private sealed record RouteData(string Name, string Origin, string Destination, decimal DistanceKm);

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