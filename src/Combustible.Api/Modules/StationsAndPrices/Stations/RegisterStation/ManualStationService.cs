using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.States;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.RegisterStation;

public class ManualStationService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    private const decimal MinLatitude = -90m;
    private const decimal MaxLatitude = 90m;
    private const decimal MinLongitude = -180m;
    private const decimal MaxLongitude = 180m;

    public async Task<ManualStationOutcome> CreateAsync(ManualStationRequest request, CancellationToken cancellationToken)
    {
        var errors = new Errors();
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            errors.Add("name", "El nombre es obligatorio.");
        }
        else if (name.Length > FuelStation.NameMaxLength)
        {
            errors.Add("name", $"El nombre no puede exceder {FuelStation.NameMaxLength} caracteres.");
        }

        var creId = request.CreId?.Trim();
        if (creId is { Length: 0 })
        {
            creId = null;
        }

        if (creId is { Length: > FuelStation.CreIdMaxLength })
        {
            errors.Add("creId", $"El permiso no puede exceder {FuelStation.CreIdMaxLength} caracteres.");
        }
        else if (creId is not null)
        {
            // Checked here and not with a unique index: a repeated permit in a CNE file must not break the import.
            var existingName = await db.Set<FuelStation>()
                .Where(s => s.CreId == creId)
                .Select(s => s.Name)
                .FirstOrDefaultAsync(cancellationToken);
            if (existingName is not null)
            {
                errors.Add("creId", $"Ya existe la estación «{existingName}» con este permiso.");
            }
        }

        if (request.StateId is not { } stateId)
        {
            errors.Add("stateId", "La entidad federativa es obligatoria.");
        }
        else if (!await db.Set<State>().AnyAsync(s => s.Id == stateId, cancellationToken))
        {
            errors.Add("stateId", "La entidad federativa no existe.");
        }

        if (request.Latitude is { } latitude && (latitude < MinLatitude || latitude > MaxLatitude))
        {
            errors.Add("latitude", $"La latitud debe estar entre {MinLatitude} y {MaxLatitude}.");
        }

        if (request.Longitude is { } longitude && (longitude < MinLongitude || longitude > MaxLongitude))
        {
            errors.Add("longitude", $"La longitud debe estar entre {MinLongitude} y {MaxLongitude}.");
        }

        if (request.Latitude is null && request.Longitude is not null)
        {
            errors.Add("latitude", "Captura la latitud.");
        }

        if (request.Latitude is not null && request.Longitude is null)
        {
            errors.Add("longitude", "Captura la longitud.");
        }

        if (errors.Any)
        {
            return ManualStationOutcome.Invalid(errors.ToDictionary());
        }

        var station = new FuelStation
        {
            Id = Guid.NewGuid(),
            Name = name!,
            CreId = creId,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            StateId = request.StateId,
            MunicipalityId = null,
            Origin = FuelStationOrigin.Manual,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };
        db.Add(station);
        await db.SaveChangesAsync(cancellationToken);

        var response = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == station.Id)
            .ToResponse(db)
            .SingleAsync(cancellationToken);
        return ManualStationOutcome.Ok(response);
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