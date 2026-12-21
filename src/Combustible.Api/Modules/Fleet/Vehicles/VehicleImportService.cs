using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Vehicles;

/// <summary>One line of the file. Tank, performance and km per day are optional: without them the catalog values are kept.</summary>
public record ImportVehicleRow(
    string? Plate,
    string? Brand,
    string? Model,
    int? Year,
    string? FuelType,
    decimal? TankLiters,
    decimal? KmPerLiter,
    decimal? KmPerDay);

/// <param name="Apply"><c>false</c> only validates: nothing is saved and the answer says what would happen.</param>
public record ImportVehiclesRequest(IReadOnlyList<ImportVehicleRow>? Rows, bool Apply);

public record ImportVehicleError(int Row, string Message);

public record ImportVehiclesResponse(bool Applied, int Created, int Updated, IReadOnlyList<ImportVehicleError> Errors);

/// <summary>
/// Bulk create or update of vehicles by plate, reusing the rules of the single create and edit. With <c>Apply = false</c> the
/// whole file runs inside a transaction that is rolled back, so the preview is exactly what applying would do.
/// </summary>
public class VehicleImportService(AppDbContext db, VehicleService vehicles)
{
    public const int MaxRows = 500;

    public async Task<Outcome<ImportVehiclesResponse>> ImportAsync(
        ImportVehiclesRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        if (request.Rows is not { Count: > 0 } rows)
        {
            return Invalid("El archivo no tiene vehículos.");
        }

        if (rows.Count > MaxRows)
        {
            return Invalid($"Importa máximo {MaxRows} vehículos por archivo.");
        }

        var brands = rows.Select(r => (r.Brand ?? string.Empty).Trim().ToLower()).Distinct().ToList();
        var models = await (from m in db.Set<VehicleModel>().AsNoTracking()
                            join f in db.Set<FuelType>() on m.FuelTypeId equals f.Id
                            where brands.Contains(m.Brand.ToLower())
                            select new CatalogModel(m.Id, m.Brand, m.Model, m.Year, f.Name))
            .ToListAsync(cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var errors = new List<ImportVehicleError>();
        var created = 0;
        var updated = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            // A row is all or nothing: a vehicle created before its specs were rejected must not stay.
            await transaction.CreateSavepointAsync("row", cancellationToken);
            var result = await ImportRowAsync(rows[i], models, companyId, cancellationToken);
            db.ChangeTracker.Clear();
            if (result.Kind == RowKind.Failed)
            {
                await transaction.RollbackToSavepointAsync("row", cancellationToken);
            }
            switch (result.Kind)
            {
                case RowKind.Created:
                    created++;
                    break;
                case RowKind.Updated:
                    updated++;
                    break;
                default:
                    errors.Add(new ImportVehicleError(i + 1, result.Message!));
                    break;
            }
        }

        if (request.Apply)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        return Outcome<ImportVehiclesResponse>.Ok(new ImportVehiclesResponse(request.Apply, created, updated, errors));
    }

    private async Task<RowResult> ImportRowAsync(
        ImportVehicleRow row,
        List<CatalogModel> models,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var plate = row.Plate?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(plate))
        {
            return RowResult.Failed("Falta la placa.");
        }

        var model = FindModel(row, models, out var problem);
        if (model is null)
        {
            return RowResult.Failed(problem!);
        }

        var existing = await db.Set<Vehicle>().AsNoTracking().FirstOrDefaultAsync(v => v.Plate == plate, cancellationToken);
        if (existing is not null)
        {
            if (existing.VehicleModelId != model.Id)
            {
                return RowResult.Failed("La placa ya existe con otro modelo; el modelo no se puede cambiar.");
            }

            return await SaveSpecsAsync(existing.Id, row, existing.TankLiters, existing.CombinedKmPerLiter, existing.KmPerDay, RowKind.Updated, cancellationToken);
        }

        var outcome = await vehicles.CreateAsync(new CreateVehicleRequest(plate, model.Id), companyId, cancellationToken);
        if (outcome.Status != OutcomeStatus.Created)
        {
            return RowResult.Failed(MessageOf(outcome));
        }

        var vehicle = outcome.Value!;
        return row.TankLiters is null && row.KmPerLiter is null && row.KmPerDay is null
            ? new RowResult(RowKind.Created)
            : await SaveSpecsAsync(vehicle.Id, row, vehicle.TankLiters, vehicle.CombinedKmPerLiter, null, RowKind.Created, cancellationToken);
    }

    private async Task<RowResult> SaveSpecsAsync(
        Guid id,
        ImportVehicleRow row,
        decimal tank,
        decimal kmPerLiter,
        decimal? kmPerDay,
        RowKind success,
        CancellationToken cancellationToken)
    {
        var outcome = await vehicles.UpdateSpecsAsync(
            id,
            new UpdateVehicleRequest(row.TankLiters ?? tank, row.KmPerLiter ?? kmPerLiter, row.KmPerDay ?? kmPerDay),
            cancellationToken);
        return outcome.Status == OutcomeStatus.Ok ? new RowResult(success) : RowResult.Failed(MessageOf(outcome));
    }

    private static CatalogModel? FindModel(ImportVehicleRow row, List<CatalogModel> models, out string? problem)
    {
        var label = $"{row.Brand} {row.Model} {row.Year}".Trim();
        var matches = models.Where(m =>
                Same(m.Brand, row.Brand) && Same(m.Model, row.Model) && m.Year == row.Year
                && (string.IsNullOrWhiteSpace(row.FuelType) || Same(m.FuelType, row.FuelType)))
            .ToList();
        problem = matches.Count switch
        {
            1 => null,
            0 => $"No existe el modelo «{label}» en el catálogo.",
            _ => $"Hay más de un modelo «{label}»; indica el combustible.",
        };
        return matches.Count == 1 ? matches[0] : null;
    }

    private static bool Same(string catalog, string? text) =>
        string.Equals(catalog.Trim(), text?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string MessageOf<T>(Outcome<T> outcome) =>
        outcome.Errors is { Count: > 0 } errors
            ? string.Join(" ", errors.Values.SelectMany(v => v))
            : outcome.Message ?? "No se pudo guardar el vehículo.";

    private static Outcome<ImportVehiclesResponse> Invalid(string message) =>
        Outcome<ImportVehiclesResponse>.Invalid(new Dictionary<string, string[]> { ["rows"] = [message] });

    private enum RowKind
    {
        Created,
        Updated,
        Failed,
    }

    private sealed record RowResult(RowKind Kind, string? Message = null)
    {
        public static RowResult Failed(string message) => new(RowKind.Failed, message);
    }

    private sealed record CatalogModel(Guid Id, string Brand, string Model, int Year, string FuelType);
}