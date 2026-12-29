using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Assignments;

/// <summary>One line of the file: driver, vehicle and route are given by name or plate, as in the CSV.</summary>
public record ImportAssignmentRow(DateOnly? Date, string? Driver, string? Plate, string? Route);

public record ImportAssignmentsRequest(IReadOnlyList<ImportAssignmentRow>? Rows);

/// <summary><c>Row</c> is the 1-based position in the request; the first data line of a CSV is row 1.</summary>
public record ImportAssignmentError(int Row, string Message);

public record ImportAssignmentsResponse(int Imported, int Created, int Updated, IReadOnlyList<ImportAssignmentError> Errors);

/// <summary>
/// Imports assignments by (date, driver): an existing one is updated, so importing the same file twice changes nothing.
/// A line with an error does not stop the others.
/// </summary>
public class AssignmentImportService(AppDbContext db, AssignmentService assignments)
{
    public const int MaxRows = 500;

    public async Task<Outcome<ImportAssignmentsResponse>> ImportAsync(
        ImportAssignmentsRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        if (request.Rows is not { Count: > 0 } rows)
        {
            return Invalid("rows", "El archivo no tiene asignaciones.");
        }

        if (rows.Count > MaxRows)
        {
            return Invalid("rows", $"Importa máximo {MaxRows} asignaciones por archivo.");
        }

        var drivers = await db.Set<Driver>().AsNoTracking().Select(d => new Named(d.Id, d.Name)).ToListAsync(cancellationToken);
        var vehicles = await db.Set<Vehicle>().AsNoTracking().Select(v => new Named(v.Id, v.Plate)).ToListAsync(cancellationToken);
        var routes = await db.Set<FleetRoute>().AsNoTracking().Select(r => new Named(r.Id, r.Name)).ToListAsync(cancellationToken);

        var errors = new List<ImportAssignmentError>();
        var created = 0;
        var updated = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var problems = new List<string>();
            if (row.Date is null)
            {
                problems.Add("La fecha es obligatoria (AAAA-MM-DD).");
            }

            var driverId = Resolve(drivers, row.Driver, "conductor", problems);
            var vehicleId = Resolve(vehicles, row.Plate, "vehículo", problems);
            var routeId = Resolve(routes, row.Route, "ruta", problems);
            if (problems.Count > 0)
            {
                errors.Add(new ImportAssignmentError(i + 1, string.Join(" ", problems)));
                continue;
            }

            var save = new SaveAssignmentRequest(row.Date, driverId, vehicleId, routeId);
            var existing = await db.Set<Assignment>().AsNoTracking()
                .Where(a => a.Date == row.Date && a.DriverId == driverId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(cancellationToken);
            var outcome = existing is { } id
                ? await assignments.UpdateAsync(id, save, cancellationToken)
                : await assignments.CreateAsync(save, companyId, cancellationToken);
            db.ChangeTracker.Clear();

            switch (outcome.Status)
            {
                case OutcomeStatus.Created:
                    created++;
                    break;
                case OutcomeStatus.Ok:
                    updated++;
                    break;
                default:
                    errors.Add(new ImportAssignmentError(i + 1, MessageOf(outcome)));
                    break;
            }
        }

        return Outcome<ImportAssignmentsResponse>.Ok(new ImportAssignmentsResponse(created + updated, created, updated, errors));
    }

    private static Guid? Resolve(List<Named> items, string? text, string label, List<string> problems)
    {
        var name = text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            problems.Add($"Falta {Article(label)} {label}.");
            return null;
        }

        var matches = items.Where(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        switch (matches.Count)
        {
            case 1:
                return matches[0].Id;
            case 0:
                problems.Add($"No existe {Article(label)} {label} «{name}».");
                return null;
            default:
                problems.Add($"Hay más de {(label == "ruta" ? "una ruta llamada" : $"un {label} llamado")} «{name}».");
                return null;
        }
    }

    // "ruta" is the only feminine label.
    private static string Article(string label) => label == "ruta" ? "la" : "el";

    private static string MessageOf(Outcome<AssignmentResponse> outcome) =>
        outcome.Errors is { Count: > 0 } errors
            ? string.Join(" ", errors.Values.SelectMany(v => v))
            : outcome.Message ?? "No se pudo guardar la asignación.";

    private static Outcome<ImportAssignmentsResponse> Invalid(string field, string message) =>
        Outcome<ImportAssignmentsResponse>.Invalid(new Dictionary<string, string[]> { [field] = [message] });

    private sealed record Named(Guid Id, string Name);
}