using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Vehicles;

public class VehicleService(
    AppDbContext db,
    CompanySettingsService companySettings,
    ICurrentUser currentUser,
    AuditLogService auditLog,
    TimeProvider timeProvider)
{
    public const string DuplicatePlateMessage = "Ya existe un vehículo con esa placa en la empresa.";

    private const int MaxPageSize = 100;
    private const int MaxPlateLength = 20;
    private const decimal MaxTankLiters = 99999.99m;
    private const decimal MaxKmPerLiter = 9999.99m;
    private const decimal MaxKmPerDay = ClientSettingsDefaults.MaxKmPerDay;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<PagedResponse<VehicleResponse>> ListAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = Rows();
        if (search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(r =>
                r.Vehicle.Plate.Contains(term) || r.Model.Brand.Contains(term) || r.Model.Model.Contains(term));
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(r => r.Vehicle.Plate).ThenBy(r => r.Vehicle.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var defaults = new Dictionary<Guid, decimal>();
        foreach (var companyId in rows.Select(r => r.Vehicle.CompanyId).Distinct())
        {
            defaults[companyId] = await DefaultKmPerDayAsync(companyId, cancellationToken);
        }

        return new PagedResponse<VehicleResponse>(
            rows.Select(row => ToResponse(row, defaults[row.Vehicle.CompanyId])).ToList(),
            page,
            pageSize,
            total);
    }

    public async Task<Outcome<VehicleResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await Rows().FirstOrDefaultAsync(r => r.Vehicle.Id == id, cancellationToken);
        return row is null
            ? NotFound(id)
            : Outcome<VehicleResponse>.Ok(ToResponse(row, await DefaultKmPerDayAsync(row.Vehicle.CompanyId, cancellationToken)));
    }

    public async Task<Outcome<VehicleResponse>> CreateAsync(
        CreateVehicleRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = new Errors();
        var plate = NormalizePlate(request.Plate);
        if (plate.Length == 0)
        {
            errors.Add("plate", "La placa es obligatoria.");
        }
        else if (plate.Length > MaxPlateLength)
        {
            errors.Add("plate", $"La placa no puede exceder {MaxPlateLength} caracteres.");
        }

        var model = await FindModelAsync(request.VehicleModelId, errors, cancellationToken);
        if (errors.Any)
        {
            return Outcome<VehicleResponse>.Invalid(errors.ToDictionary());
        }

        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Plate = plate,
            VehicleModelId = model!.Id,
            FuelTypeId = model.FuelTypeId,
            TankLiters = model.TankLiters,
            CombinedKmPerLiter = model.CombinedKmPerLiter,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(vehicle);
        auditLog.Record(
            companyId,
            AuditAction.Created,
            nameof(Vehicle),
            vehicle.Id,
            $"Dio de alta el vehículo {plate}",
            after: new { plate, vehicle.VehicleModelId, vehicle.TankLiters, vehicle.CombinedKmPerLiter });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<VehicleResponse>.Conflict(DuplicatePlateMessage);
        }

        var row = await Rows().SingleAsync(r => r.Vehicle.Id == vehicle.Id, cancellationToken);
        return Outcome<VehicleResponse>.Created(ToResponse(row, await DefaultKmPerDayAsync(companyId, cancellationToken)));
    }

    public async Task<Outcome<VehicleResponse>> UpdateSpecsAsync(
        Guid id,
        UpdateVehicleRequest request,
        CancellationToken cancellationToken)
    {
        var vehicle = await db.Set<Vehicle>().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vehicle is null)
        {
            return NotFound(id);
        }

        if (!vehicle.IsActive)
        {
            return Outcome<VehicleResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["vehicle"] = ["El vehículo está dado de baja. Reactívalo para editarlo."],
            });
        }

        var errors = new Errors();
        ValidateTank(request.TankLiters, errors);
        ValidatePerformance(request.CombinedKmPerLiter, errors);
        ValidateKmPerDay(request.KmPerDay, errors);
        if (errors.Any)
        {
            return Outcome<VehicleResponse>.Invalid(errors.ToDictionary());
        }

        var model = await db.Set<VehicleModel>().AsNoTracking()
            .SingleAsync(m => m.Id == vehicle.VehicleModelId, cancellationToken);
        var before = SpecsValues.From(vehicle);
        vehicle.TankLiters = Math.Round(request.TankLiters!.Value, 2);
        vehicle.TankLitersAdjusted = vehicle.TankLiters != model.TankLiters;
        vehicle.CombinedKmPerLiter = Math.Round(request.CombinedKmPerLiter!.Value, 2);
        vehicle.CombinedKmPerLiterAdjusted = vehicle.CombinedKmPerLiter != model.CombinedKmPerLiter;
        vehicle.KmPerDay = request.KmPerDay is { } kmPerDay ? Math.Round(kmPerDay, 2) : null;
        vehicle.UpdatedAt = timeProvider.GetUtcNow();
        vehicle.UpdatedBy = currentUser.Name;
        if (AuditDiff.Changes(before, SpecsValues.From(vehicle)) is { } changes)
        {
            auditLog.Record(vehicle.CompanyId, AuditAction.Updated, nameof(Vehicle), vehicle.Id, $"Cambió las especificaciones del vehículo {vehicle.Plate}", changes.Before, changes.After);
        }

        await db.SaveChangesAsync(cancellationToken);

        var row = await Rows().SingleAsync(r => r.Vehicle.Id == vehicle.Id, cancellationToken);
        return Outcome<VehicleResponse>.Ok(ToResponse(row, await DefaultKmPerDayAsync(vehicle.CompanyId, cancellationToken)));
    }

    public async Task<Outcome<VehicleResponse>> SetStatusAsync(
        Guid id,
        SetVehicleStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Active is not { } active)
        {
            return Outcome<VehicleResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["active"] = ["El estado del vehículo es obligatorio."],
            });
        }

        var vehicle = await db.Set<Vehicle>().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (vehicle is null)
        {
            return NotFound(id);
        }

        var before = new StatusValues(vehicle.IsActive);
        vehicle.IsActive = active;
        vehicle.UpdatedAt = timeProvider.GetUtcNow();
        vehicle.UpdatedBy = currentUser.Name;
        if (AuditDiff.Changes(before, new StatusValues(vehicle.IsActive)) is { } changes)
        {
            var summary = active ? $"Reactivó el vehículo {vehicle.Plate}" : $"Dio de baja el vehículo {vehicle.Plate}";
            auditLog.Record(vehicle.CompanyId, AuditAction.StatusChanged, nameof(Vehicle), vehicle.Id, summary, changes.Before, changes.After);
        }

        await db.SaveChangesAsync(cancellationToken);

        var row = await Rows().SingleAsync(r => r.Vehicle.Id == vehicle.Id, cancellationToken);
        return Outcome<VehicleResponse>.Ok(ToResponse(row, await DefaultKmPerDayAsync(vehicle.CompanyId, cancellationToken)));
    }

    private async Task<decimal> DefaultKmPerDayAsync(Guid companyId, CancellationToken cancellationToken) =>
        (await companySettings.GetAsync(companyId, cancellationToken)).DefaultKmPerDay;

    private async Task<VehicleModel?> FindModelAsync(Guid? modelId, Errors errors, CancellationToken cancellationToken)
    {
        if (modelId is not { } id)
        {
            errors.Add("vehicleModelId", "El modelo es obligatorio.");
            return null;
        }

        var model = await db.Set<VehicleModel>().AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (model is null)
        {
            errors.Add("vehicleModelId", "El modelo no existe.");
        }

        return model;
    }

    private static string NormalizePlate(string? plate) => plate?.Trim().ToUpperInvariant() ?? string.Empty;

    private static void ValidateTank(decimal? tankLiters, Errors errors)
    {
        if (tankLiters is not { } tank)
        {
            errors.Add("tankLiters", "La capacidad del tanque es obligatoria.");
        }
        else if (tank <= 0 || tank > MaxTankLiters)
        {
            errors.Add("tankLiters", $"La capacidad del tanque debe ser mayor que 0 y no exceder {MaxTankLiters} litros.");
        }
    }

    private static void ValidatePerformance(decimal? kmPerLiter, Errors errors)
    {
        if (kmPerLiter is not { } km)
        {
            errors.Add("combinedKmPerLiter", "El rendimiento es obligatorio.");
        }
        else if (km <= 0 || km > MaxKmPerLiter)
        {
            errors.Add("combinedKmPerLiter", $"El rendimiento debe ser mayor que 0 y no exceder {MaxKmPerLiter}.");
        }
    }

    private static void ValidateKmPerDay(decimal? kmPerDay, Errors errors)
    {
        if (kmPerDay is not { } km)
        {
            return;
        }

        if (km <= 0 || km > MaxKmPerDay)
        {
            errors.Add("kmPerDay", $"Los km por día deben ser mayores que 0 y no exceder {MaxKmPerDay}.");
        }
    }

    private static Outcome<VehicleResponse> NotFound(Guid id) =>
        Outcome<VehicleResponse>.NotFound($"No existe el vehículo '{id}'.");

    private IQueryable<Row> Rows() =>
        from v in db.Set<Vehicle>().AsNoTracking()
        join m in db.Set<VehicleModel>() on v.VehicleModelId equals m.Id
        join f in db.Set<FuelType>() on v.FuelTypeId equals f.Id
        select new Row
        {
            Vehicle = v,
            Model = m,
            FuelTypeName = f.Name,
        };

    private static VehicleResponse ToResponse(Row row, decimal companyDefaultKmPerDay) => new(
        row.Vehicle.Id,
        row.Vehicle.Plate,
        row.Vehicle.VehicleModelId,
        row.Model.Brand,
        row.Model.Model,
        row.Model.Year,
        row.Vehicle.FuelTypeId,
        row.FuelTypeName,
        row.Vehicle.TankLiters,
        row.Vehicle.TankLitersAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
        row.Vehicle.CombinedKmPerLiter,
        row.Vehicle.CombinedKmPerLiterAdjusted ? VehicleValueSource.Adjusted : VehicleValueSource.Catalog,
        row.Vehicle.KmPerDay,
        row.Vehicle.KmPerDay ?? companyDefaultKmPerDay,
        row.Vehicle.KmPerDay is null ? VehicleKmPerDaySource.CompanyDefault : VehicleKmPerDaySource.Vehicle,
        row.Vehicle.IsActive);

    /// <summary>The editable specs of a vehicle, compared before and after an update to build the change log entry.</summary>
    private sealed record SpecsValues(
        decimal TankLiters,
        bool TankLitersAdjusted,
        decimal CombinedKmPerLiter,
        bool CombinedKmPerLiterAdjusted,
        decimal? KmPerDay)
    {
        public static SpecsValues From(Vehicle vehicle) =>
            new(vehicle.TankLiters, vehicle.TankLitersAdjusted, vehicle.CombinedKmPerLiter, vehicle.CombinedKmPerLiterAdjusted, vehicle.KmPerDay);
    }

    private sealed record StatusValues(bool IsActive);

    private sealed class Row
    {
        public required Vehicle Vehicle { get; init; }

        public required VehicleModel Model { get; init; }

        public required string FuelTypeName { get; init; }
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