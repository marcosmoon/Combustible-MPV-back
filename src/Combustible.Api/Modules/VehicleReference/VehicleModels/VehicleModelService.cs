using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

public class VehicleModelService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string DuplicateMessage = "Ya existe un modelo con la misma marca, modelo, año y combustible.";
    public const string OfficialDataMessage = "Los datos oficiales de CONUEE no se pueden editar.";

    private const int MaxPageSize = 100;
    private const int MinYear = 1990;
    private const decimal MaxKmPerLiter = 9999.99m;
    private const decimal MaxTankLiters = 99999.99m;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<PagedResponse<VehicleModelResponse>> ListAsync(
        string? search,
        VehicleModelOrigin? origin,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = Rows();
        if (search?.Trim() is { Length: > 0 } term)
        {
            query = query.Where(r => r.Model.Brand.Contains(term) || r.Model.Model.Contains(term));
        }

        if (origin is { } o)
        {
            query = query.Where(r => r.Model.Origin == o);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(r => r.Model.Brand).ThenBy(r => r.Model.Model).ThenBy(r => r.Model.Year).ThenBy(r => r.Model.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResponse<VehicleModelResponse>(rows.Select(ToResponse).ToList(), page, pageSize, total);
    }

    public async Task<Outcome<VehicleModelResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await Rows().FirstOrDefaultAsync(r => r.Model.Id == id, cancellationToken);
        return row is null ? NotFound(id) : Outcome<VehicleModelResponse>.Ok(ToResponse(row));
    }

    public async Task<Outcome<VehicleModelResponse>> CreateFromConueeAsync(CreateFromConueeRequest request, CancellationToken cancellationToken)
    {
        var errors = new Errors();
        ValidateTank(request.TankLiters, errors);
        if (request.VehicleReferenceDataId is null)
        {
            errors.Add("vehicleReferenceDataId", "Selecciona un registro del catálogo CONUEE.");
        }

        var data = request.VehicleReferenceDataId is { } dataId
            ? await db.Set<VehicleReferenceData>().AsNoTracking().FirstOrDefaultAsync(d => d.Id == dataId, cancellationToken)
            : null;
        IReadOnlyList<Guid> allowed = [];
        if (request.VehicleReferenceDataId is not null)
        {
            if (data is null)
            {
                errors.Add("vehicleReferenceDataId", "El registro del catálogo CONUEE no existe.");
            }
            else if (!data.IsApplicable || data.CombinedKmPerLiter is null)
            {
                errors.Add("vehicleReferenceDataId", "El registro del catálogo CONUEE no es aplicable.");
            }
            else
            {
                allowed = FuelCompatibility.AllowedFuelTypeIds(data.FuelTypeText);
                if (allowed.Count == 0)
                {
                    errors.Add("vehicleReferenceDataId", "El tipo de combustible del registro no tiene un combustible compatible.");
                }
            }
        }

        var fuelTypeId = request.FuelTypeId;
        if (allowed.Count > 0)
        {
            fuelTypeId ??= allowed is [var only] ? only : null;
            if (fuelTypeId is null)
            {
                errors.Add("fuelTypeId", "Selecciona el combustible.");
            }
            else if (!allowed.Contains(fuelTypeId.Value))
            {
                errors.Add("fuelTypeId", "El combustible no es compatible con el tipo de combustible del catálogo CONUEE.");
            }
        }

        if (errors.Any)
        {
            return Outcome<VehicleModelResponse>.Invalid(errors.ToDictionary());
        }

        var model = NewModel(VehicleModelOrigin.Conuee, data!.Brand, data.Model, data.Year, fuelTypeId!.Value, data.CombinedKmPerLiter!.Value, request.TankLiters!.Value, data.Id);
        return await SaveNewAsync(model, cancellationToken);
    }

    public async Task<Outcome<VehicleModelResponse>> CreateManualAsync(VehicleModelRequest request, CancellationToken cancellationToken)
    {
        var errors = await ValidateAsync(request, cancellationToken);
        if (errors.Any)
        {
            return Outcome<VehicleModelResponse>.Invalid(errors.ToDictionary());
        }

        var model = NewModel(
            VehicleModelOrigin.Manual,
            request.Brand!.Trim(),
            request.Model!.Trim(),
            request.Year!.Value,
            request.FuelTypeId!.Value,
            request.CombinedKmPerLiter!.Value,
            request.TankLiters!.Value,
            null);
        return await SaveNewAsync(model, cancellationToken);
    }

    public async Task<Outcome<VehicleModelResponse>> UpdateAsync(Guid id, VehicleModelRequest request, CancellationToken cancellationToken)
    {
        var model = await db.Set<VehicleModel>().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (model is null)
        {
            return NotFound(id);
        }

        var errors = await ValidateAsync(request, cancellationToken);
        if (errors.Any)
        {
            return Outcome<VehicleModelResponse>.Invalid(errors.ToDictionary());
        }

        if (model.Origin == VehicleModelOrigin.Conuee)
        {
            var data = await db.Set<VehicleReferenceData>().AsNoTracking().SingleAsync(d => d.Id == model.VehicleReferenceDataId, cancellationToken);
            var changesOfficialData = request.Brand!.Trim() != model.Brand
                || request.Model!.Trim() != model.Model
                || request.Year != model.Year
                || Math.Round(request.CombinedKmPerLiter!.Value, 2) != model.CombinedKmPerLiter;
            if (changesOfficialData)
            {
                return Outcome<VehicleModelResponse>.BadRequest(OfficialDataMessage);
            }

            if (!FuelCompatibility.AllowedFuelTypeIds(data.FuelTypeText).Contains(request.FuelTypeId!.Value))
            {
                errors.Add("fuelTypeId", "El combustible no es compatible con el tipo de combustible del catálogo CONUEE.");
                return Outcome<VehicleModelResponse>.Invalid(errors.ToDictionary());
            }
        }
        else
        {
            model.Brand = request.Brand!.Trim();
            model.Model = request.Model!.Trim();
            model.Year = request.Year!.Value;
            model.CombinedKmPerLiter = Math.Round(request.CombinedKmPerLiter!.Value, 2);
        }

        model.FuelTypeId = request.FuelTypeId!.Value;
        model.TankLiters = Math.Round(request.TankLiters!.Value, 2);
        model.UpdatedAt = timeProvider.GetUtcNow();
        model.UpdatedBy = currentUser.Name;

        return await SaveAsync(model, Outcome<VehicleModelResponse>.Ok, cancellationToken);
    }

    private VehicleModel NewModel(
        VehicleModelOrigin origin,
        string brand,
        string model,
        int year,
        Guid fuelTypeId,
        decimal kmPerLiter,
        decimal tankLiters,
        Guid? referenceDataId) => new()
        {
            Id = Guid.NewGuid(),
            Brand = brand,
            Model = model,
            Year = year,
            FuelTypeId = fuelTypeId,
            CombinedKmPerLiter = Math.Round(kmPerLiter, 2),
            TankLiters = Math.Round(tankLiters, 2),
            Origin = origin,
            VehicleReferenceDataId = referenceDataId,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

    private async Task<Outcome<VehicleModelResponse>> SaveNewAsync(VehicleModel model, CancellationToken cancellationToken)
    {
        db.Add(model);
        return await SaveAsync(model, Outcome<VehicleModelResponse>.Created, cancellationToken);
    }

    private async Task<Outcome<VehicleModelResponse>> SaveAsync(
        VehicleModel model,
        Func<VehicleModelResponse, Outcome<VehicleModelResponse>> success,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<VehicleModelResponse>.Conflict(DuplicateMessage);
        }

        var row = await Rows().SingleAsync(r => r.Model.Id == model.Id, cancellationToken);
        return success(ToResponse(row));
    }

    private async Task<Errors> ValidateAsync(VehicleModelRequest request, CancellationToken cancellationToken)
    {
        var errors = new Errors();
        ValidateText(request.Brand, "brand", "La marca", 100, errors);
        ValidateText(request.Model, "model", "El modelo", 200, errors);

        var maxYear = timeProvider.GetUtcNow().Year + 1;
        if (request.Year is not { } year)
        {
            errors.Add("year", "El año es obligatorio.");
        }
        else if (year < MinYear || year > maxYear)
        {
            errors.Add("year", $"El año debe estar entre {MinYear} y {maxYear}.");
        }

        if (request.FuelTypeId is not { } fuelTypeId)
        {
            errors.Add("fuelTypeId", "El combustible es obligatorio.");
        }
        else if (!await db.Set<FuelType>().AnyAsync(f => f.Id == fuelTypeId, cancellationToken))
        {
            errors.Add("fuelTypeId", "El combustible no existe.");
        }

        if (request.CombinedKmPerLiter is not { } km)
        {
            errors.Add("combinedKmPerLiter", "El rendimiento combinado es obligatorio.");
        }
        else if (km <= 0 || km > MaxKmPerLiter)
        {
            errors.Add("combinedKmPerLiter", $"El rendimiento combinado debe ser mayor que 0 y no exceder {MaxKmPerLiter}.");
        }

        ValidateTank(request.TankLiters, errors);
        return errors;
    }

    private static void ValidateText(string? value, string field, string label, int maxLength, Errors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(field, $"{label} es obligatorio.");
        }
        else if (value.Trim().Length > maxLength)
        {
            errors.Add(field, $"{label} no puede exceder {maxLength} caracteres.");
        }
    }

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

    private static Outcome<VehicleModelResponse> NotFound(Guid id) =>
        Outcome<VehicleModelResponse>.NotFound($"No existe el modelo de vehículo '{id}'.");

    private IQueryable<Row> Rows() =>
        from m in db.Set<VehicleModel>().AsNoTracking()
        join f in db.Set<FuelType>() on m.FuelTypeId equals f.Id
        join d0 in db.Set<VehicleReferenceData>() on m.VehicleReferenceDataId equals (Guid?)d0.Id into dataGroup
        from d in dataGroup.DefaultIfEmpty()
        join v0 in db.Set<VehicleCatalogVersion>() on (Guid?)d.VehicleCatalogVersionId equals (Guid?)v0.Id into versionGroup
        from v in versionGroup.DefaultIfEmpty()
        select new Row
        {
            Model = m,
            FuelTypeName = f.Name,
            ConueeFuelText = d.FuelTypeText,
            ConueeVersionFileName = v.FileName,
        };

    private static VehicleModelResponse ToResponse(Row row) => new(
        row.Model.Id,
        row.Model.Brand,
        row.Model.Model,
        row.Model.Year,
        row.Model.FuelTypeId,
        row.FuelTypeName,
        row.Model.CombinedKmPerLiter,
        row.Model.TankLiters,
        row.Model.Origin,
        row.Model.VehicleReferenceDataId,
        row.Model.Origin == VehicleModelOrigin.Conuee ? FuelCompatibility.AllowedFuelTypeIds(row.ConueeFuelText) : FuelCompatibility.AllFuelTypeIds,
        row.ConueeVersionFileName);

    private sealed class Row
    {
        public required VehicleModel Model { get; init; }

        public required string FuelTypeName { get; init; }

        public string? ConueeFuelText { get; init; }

        public string? ConueeVersionFileName { get; init; }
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