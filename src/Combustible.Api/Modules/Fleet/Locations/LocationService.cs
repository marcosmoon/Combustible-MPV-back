using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Locations;

public class LocationService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string DuplicateNameMessage = "Ya existe una ubicación con ese nombre en la empresa.";

    private const int MaxPageSize = 100;
    private const int MaxNameLength = 150;
    private const int MaxStateLength = 100;
    private const int MaxMunicipalityLength = 100;
    private const int MaxAddressLength = 250;
    private const int MaxPlaceIdLength = 300;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<IReadOnlyList<string>> ListStatesAsync(CancellationToken cancellationToken) =>
        await db.States.AsNoTracking().OrderBy(s => s.Name).Select(s => s.Name).ToListAsync(cancellationToken);

    public async Task<PagedResponse<LocationResponse>> ListAsync(
        string? search,
        bool activeOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.Set<Location>().AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(l => l.IsActive);
        }

        if (search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(l => l.Name.Contains(term)
                || (l.State != null && l.State.Contains(term))
                || (l.Municipality != null && l.Municipality.Contains(term)));
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var locations = await query
            .OrderBy(l => l.Name).ThenBy(l => l.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<LocationResponse>(locations.Select(ToResponse).ToList(), page, pageSize, total);
    }

    public async Task<Outcome<LocationResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var location = await db.Set<Location>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        return location is null ? NotFound(id) : Outcome<LocationResponse>.Ok(ToResponse(location));
    }

    public async Task<Outcome<LocationResponse>> CreateAsync(
        SaveLocationRequest request,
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
            return Outcome<LocationResponse>.Invalid(errors.ToDictionary());
        }

        var location = new Location
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = data.Name,
            State = data.State,
            Municipality = data.Municipality,
            Address = data.Address,
            Latitude = data.Latitude,
            Longitude = data.Longitude,
            PlaceId = data.PlaceId,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(location);
        return await SaveAsync(location, Outcome<LocationResponse>.Created, cancellationToken);
    }

    /// <summary>
    /// Returns the location of a searched place, creating it the first time, so users never have to register
    /// locations before building a route.
    /// </summary>
    public async Task<Outcome<LocationResponse>> UsePlaceAsync(
        SaveLocationRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var placeId = request.PlaceId?.Trim();
        if (string.IsNullOrEmpty(placeId) || request.Latitude is null || request.Longitude is null)
        {
            return Outcome<LocationResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["placeId"] = ["Elige un lugar de los resultados."],
            });
        }

        var existing = await db.Set<Location>().AsNoTracking()
            .Where(l => l.PlaceId == placeId)
            .OrderByDescending(l => l.IsActive)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return existing.IsActive
                ? Outcome<LocationResponse>.Ok(ToResponse(existing))
                : await SetStatusAsync(existing.Id, new SetLocationStatusRequest(true), cancellationToken);
        }

        var states = await ListStatesAsync(cancellationToken);
        var state = states.FirstOrDefault(s => request.State is { } given
            && given.StartsWith(s, StringComparison.OrdinalIgnoreCase));
        var name = Cut(request.Name?.Trim() ?? string.Empty, MaxNameLength);
        for (var i = 2; await NameExistsAsync(name, excludedId: null, cancellationToken); i++)
        {
            var suffix = $" ({i})";
            name = Cut(request.Name!.Trim(), MaxNameLength - suffix.Length) + suffix;
        }

        var address = request.Address is { } text ? Cut(text, MaxAddressLength) : null;
        return await CreateAsync(request with { Name = name, State = state, Address = address }, companyId, cancellationToken);
    }

    private static string Cut(string value, int length) => value.Length > length ? value[..length] : value;

    public async Task<Outcome<LocationResponse>> UpdateAsync(
        Guid id,
        SaveLocationRequest request,
        CancellationToken cancellationToken)
    {
        var location = await db.Set<Location>().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (location is null)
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
            return Outcome<LocationResponse>.Invalid(errors.ToDictionary());
        }

        location.Name = data.Name;
        location.State = data.State;
        location.Municipality = data.Municipality;
        location.Address = data.Address;
        location.Latitude = data.Latitude;
        location.Longitude = data.Longitude;
        location.PlaceId = data.PlaceId;
        location.UpdatedAt = timeProvider.GetUtcNow();
        location.UpdatedBy = currentUser.Name;
        return await SaveAsync(location, Outcome<LocationResponse>.Ok, cancellationToken);
    }

    public async Task<Outcome<LocationResponse>> SetStatusAsync(
        Guid id,
        SetLocationStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Active is not { } active)
        {
            return Outcome<LocationResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["active"] = ["El estado de la ubicación es obligatorio."],
            });
        }

        var location = await db.Set<Location>().FirstOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (location is null)
        {
            return NotFound(id);
        }

        location.IsActive = active;
        location.UpdatedAt = timeProvider.GetUtcNow();
        location.UpdatedBy = currentUser.Name;
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<LocationResponse>.Ok(ToResponse(location));
    }

    private async Task<Outcome<LocationResponse>> SaveAsync(
        Location location,
        Func<LocationResponse, Outcome<LocationResponse>> success,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<LocationResponse>.Invalid(new Dictionary<string, string[]> { ["name"] = [DuplicateNameMessage] });
        }

        return success(ToResponse(location));
    }

    private Task<bool> NameExistsAsync(string name, Guid? excludedId, CancellationToken cancellationToken) =>
        db.Set<Location>().AsNoTracking().AnyAsync(l => l.Name == name && l.Id != excludedId, cancellationToken);

    private static Errors Validate(SaveLocationRequest request, out LocationData data)
    {
        var errors = new Errors();
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            errors.Add("name", "El nombre es obligatorio.");
        }
        else if (name.Length > MaxNameLength)
        {
            errors.Add("name", $"El nombre no puede exceder {MaxNameLength} caracteres.");
        }

        var state = ValidateOptional("state", "El estado", request.State, MaxStateLength, errors);
        var municipality = ValidateOptional("municipality", "El municipio", request.Municipality, MaxMunicipalityLength, errors);
        var address = ValidateOptional("address", "La dirección", request.Address, MaxAddressLength, errors);

        var placeId = ValidateOptional("placeId", "El identificador del lugar", request.PlaceId, MaxPlaceIdLength, errors);
        if (request.Latitude is null != request.Longitude is null)
        {
            errors.Add(request.Latitude is null ? "latitude" : "longitude", "Latitud y longitud van juntas.");
        }

        if (request.Latitude is < -90 or > 90)
        {
            errors.Add("latitude", "La latitud debe estar entre -90 y 90.");
        }

        if (request.Longitude is < -180 or > 180)
        {
            errors.Add("longitude", "La longitud debe estar entre -180 y 180.");
        }

        data = new LocationData(name, state, municipality, address, request.Latitude, request.Longitude, placeId);
        return errors;
    }

    private static string? ValidateOptional(string field, string label, string? value, int maxLength, Errors errors)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            errors.Add(field, $"{label} no puede exceder {maxLength} caracteres.");
        }

        return trimmed;
    }

    private static Outcome<LocationResponse> NotFound(Guid id) =>
        Outcome<LocationResponse>.NotFound($"No existe la ubicación '{id}'.");

    private static LocationResponse ToResponse(Location location) => new(
        location.Id,
        location.Name,
        location.State,
        location.Municipality,
        location.Address,
        location.IsActive,
        location.Latitude,
        location.Longitude,
        location.PlaceId);

    private sealed record LocationData(
        string Name,
        string? State,
        string? Municipality,
        string? Address,
        decimal? Latitude,
        decimal? Longitude,
        string? PlaceId);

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