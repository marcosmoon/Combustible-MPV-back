using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Assignments;

public enum TripStatus
{
    Pending,
    WithinMargin,
    NeedsExplanation,
    Explained,
}

public record AssignmentResponse(
    Guid Id,
    DateOnly Date,
    Guid DriverId,
    string DriverName,
    Guid VehicleId,
    string VehiclePlate,
    Guid RouteId,
    string RouteName,
    decimal PlannedKm,
    int? OdometerStart,
    int? OdometerEnd,
    int? RealKm,
    decimal? DeviationPercent,
    string? Explanation,
    TripStatus Status);

public record SaveAssignmentRequest(DateOnly? Date, Guid? DriverId, Guid? VehicleId, Guid? RouteId);

/// <summary>The return reading may come later; the explanation is kept with the trip.</summary>
public record SetOdometerRequest(int? OdometerStart, int? OdometerEnd, string? Explanation);

public class AssignmentService(
    AppDbContext db,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    CompanySettingsService companySettings)
{
    public const string DriverTakenMessage = "El conductor ya tiene una asignación ese día.";
    public const string VehicleTakenMessage = "El vehículo ya está asignado a otro conductor ese día.";
    public const string ClosedTripMessage = "El viaje ya está cerrado; quita el odómetro de regreso para cambiarlo.";

    public const string StartedTripMessage = "El viaje ya tiene odómetro; no se puede liberar.";

    private const int MaxPageSize = 100;
    private const int MaxExplanationLength = 250;
    private const int MaxOdometer = 9_999_999;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<PagedResponse<AssignmentResponse>> ListAsync(
        DateOnly? from,
        DateOnly? to,
        Guid? driverId,
        Guid? vehicleId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.Set<Assignment>().AsNoTracking()
            .Where(a => (from == null || a.Date >= from)
                && (to == null || a.Date <= to)
                && (driverId == null || a.DriverId == driverId)
                && (vehicleId == null || a.VehicleId == vehicleId));

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var rows = await Rows(query.OrderByDescending(a => a.Date).ThenBy(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize))
            .ToListAsync(cancellationToken);

        var items = rows
            .OrderByDescending(r => r.Assignment.Date).ThenBy(r => r.DriverName)
            .Select(ToResponse)
            .ToList();
        return new PagedResponse<AssignmentResponse>(items, page, pageSize, total);
    }

    public async Task<Outcome<AssignmentResponse>> CreateAsync(
        SaveAssignmentRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var (errors, plannedKm) = await ValidateAsync(request, previous: null, cancellationToken);
        if (errors.Count > 0)
        {
            return Outcome<AssignmentResponse>.Invalid(errors);
        }

        var assignment = new Assignment
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Date = request.Date!.Value,
            DriverId = request.DriverId!.Value,
            VehicleId = request.VehicleId!.Value,
            RouteId = request.RouteId!.Value,
            PlannedKm = plannedKm,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };
        db.Add(assignment);
        return await SaveAsync(assignment.Id, Outcome<AssignmentResponse>.Created, cancellationToken);
    }

    public async Task<Outcome<AssignmentResponse>> UpdateAsync(
        Guid id,
        SaveAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        var assignment = await db.Set<Assignment>().FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return NotFound(id);
        }

        // Changing a closed trip would rewrite its deviation.
        if (assignment.OdometerEnd is not null
            && (request.Date != assignment.Date || request.DriverId != assignment.DriverId
                || request.VehicleId != assignment.VehicleId || request.RouteId != assignment.RouteId))
        {
            return Outcome<AssignmentResponse>.Invalid(new Dictionary<string, string[]> { ["date"] = [ClosedTripMessage] });
        }

        var (errors, plannedKm) = await ValidateAsync(request, assignment, cancellationToken);
        if (errors.Count > 0)
        {
            return Outcome<AssignmentResponse>.Invalid(errors);
        }

        if (assignment.RouteId != request.RouteId!.Value)
        {
            assignment.PlannedKm = plannedKm;
        }

        // The departure reading belongs to the previous vehicle.
        if (assignment.VehicleId != request.VehicleId!.Value)
        {
            assignment.OdometerStart = null;
        }

        assignment.Date = request.Date!.Value;
        assignment.DriverId = request.DriverId!.Value;
        assignment.VehicleId = request.VehicleId!.Value;
        assignment.RouteId = request.RouteId.Value;
        Touch(assignment);
        return await SaveAsync(id, Outcome<AssignmentResponse>.Ok, cancellationToken);
    }

    /// <summary>A trip with odometer readings is history for the deviation report, so only an unstarted one can be freed.</summary>
    public async Task<Outcome<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var assignment = await db.Set<Assignment>().FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return Outcome<bool>.NotFound($"No existe la asignación '{id}'.");
        }

        if (assignment.OdometerStart is not null || assignment.OdometerEnd is not null)
        {
            return Outcome<bool>.Invalid(new Dictionary<string, string[]> { ["date"] = [StartedTripMessage] });
        }

        db.Remove(assignment);
        await db.SaveChangesAsync(cancellationToken);
        return Outcome<bool>.Ok(true);
    }

    public async Task<Outcome<AssignmentResponse>> SetOdometerAsync(
        Guid id,
        SetOdometerRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var assignment = await db.Set<Assignment>().FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return NotFound(id);
        }

        var errors = new Dictionary<string, string[]>();
        if (request.OdometerStart is not { } start || start is < 0 or > MaxOdometer)
        {
            errors["odometerStart"] = ["Captura el odómetro de salida."];
        }
        else if (request.OdometerEnd is { } end && (end < start || end > MaxOdometer))
        {
            errors["odometerEnd"] = ["El odómetro de regreso no puede ser menor que el de salida."];
        }

        var explanation = request.Explanation?.Trim();
        if (explanation?.Length > MaxExplanationLength)
        {
            errors["explanation"] = [$"La explicación no puede exceder {MaxExplanationLength} caracteres."];
        }

        if (errors.Count > 0)
        {
            return Outcome<AssignmentResponse>.Invalid(errors);
        }

        assignment.OdometerStart = request.OdometerStart;
        assignment.OdometerEnd = request.OdometerEnd;
        assignment.Explanation = string.IsNullOrEmpty(explanation) ? null : explanation;
        assignment.MarginPercent = request.OdometerEnd is null
            ? null
            : assignment.MarginPercent ?? (await companySettings.GetAsync(companyId, cancellationToken)).DeviationMarginPercent;
        Touch(assignment);
        return await SaveAsync(id, Outcome<AssignmentResponse>.Ok, cancellationToken);
    }

    private void Touch(Assignment assignment)
    {
        assignment.UpdatedAt = timeProvider.GetUtcNow();
        assignment.UpdatedBy = currentUser.Name;
    }

    /// <summary>Driver, vehicle and route must exist in the company; inactive ones are rejected only when newly chosen.</summary>
    private async Task<(Dictionary<string, string[]> Errors, decimal PlannedKm)> ValidateAsync(
        SaveAssignmentRequest request,
        Assignment? previous,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var plannedKm = 0m;
        if (request.Date is null)
        {
            errors["date"] = ["La fecha es obligatoria."];
        }

        if (request.DriverId is not { } driverId
            || !await db.Set<Driver>().AnyAsync(d => d.Id == driverId, cancellationToken))
        {
            errors["driverId"] = ["Elige un conductor de la empresa."];
        }

        if (request.VehicleId is not { } vehicleId
            || !await db.Set<Vehicle>().AnyAsync(
                v => v.Id == vehicleId && (v.IsActive || (previous != null && previous.VehicleId == v.Id)),
                cancellationToken))
        {
            errors["vehicleId"] = ["Elige un vehículo activo de la empresa."];
        }

        var route = request.RouteId is { } routeId
            ? await db.Set<FleetRoute>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == routeId, cancellationToken)
            : null;
        if (route is null || (!route.IsActive && route.Id != previous?.RouteId))
        {
            errors["routeId"] = ["Elige una ruta activa de la empresa."];
        }
        else
        {
            plannedKm = route.DistanceKm;
        }

        if (errors.Count == 0)
        {
            var sameDay = db.Set<Assignment>().Where(a => a.Date == request.Date && (previous == null || a.Id != previous.Id));
            if (await sameDay.AnyAsync(a => a.DriverId == request.DriverId, cancellationToken))
            {
                errors["driverId"] = [DriverTakenMessage];
            }

            if (await sameDay.AnyAsync(a => a.VehicleId == request.VehicleId, cancellationToken))
            {
                errors["vehicleId"] = [VehicleTakenMessage];
            }
        }

        return (errors, plannedKm);
    }

    private IQueryable<Row> Rows(IQueryable<Assignment> assignments) =>
        from assignment in assignments
        join driver in db.Set<Driver>().AsNoTracking() on assignment.DriverId equals driver.Id
        join vehicle in db.Set<Vehicle>().AsNoTracking() on assignment.VehicleId equals vehicle.Id
        join route in db.Set<FleetRoute>().AsNoTracking() on assignment.RouteId equals route.Id
        select new Row { Assignment = assignment, DriverName = driver.Name, Plate = vehicle.Plate, RouteName = route.Name };

    private async Task<Outcome<AssignmentResponse>> SaveAsync(
        Guid id,
        Func<AssignmentResponse, Outcome<AssignmentResponse>> success,
        CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            var (field, message) = ex.InnerException.Message.Contains("_VehicleId", StringComparison.Ordinal)
                ? ("vehicleId", VehicleTakenMessage)
                : ("driverId", DriverTakenMessage);
            return Outcome<AssignmentResponse>.Invalid(new Dictionary<string, string[]> { [field] = [message] });
        }

        var row = await Rows(db.Set<Assignment>().AsNoTracking().Where(a => a.Id == id)).SingleAsync(cancellationToken);
        return success(ToResponse(row));
    }

    private static AssignmentResponse ToResponse(Row row)
    {
        var a = row.Assignment;
        var realKm = a.OdometerEnd - a.OdometerStart;
        decimal? deviation = realKm is { } km && a.PlannedKm > 0 ? (km - a.PlannedKm) / a.PlannedKm * 100 : null;
        var status = deviation is null
            ? TripStatus.Pending
            : Math.Abs(deviation.Value) <= a.MarginPercent
                ? TripStatus.WithinMargin
                : a.Explanation is null ? TripStatus.NeedsExplanation : TripStatus.Explained;

        return new AssignmentResponse(
            a.Id,
            a.Date,
            a.DriverId,
            row.DriverName,
            a.VehicleId,
            row.Plate,
            a.RouteId,
            row.RouteName,
            a.PlannedKm,
            a.OdometerStart,
            a.OdometerEnd,
            realKm,
            deviation is { } d ? Math.Round(d, 1) : null,
            a.Explanation,
            status);
    }

    private static Outcome<AssignmentResponse> NotFound(Guid id) =>
        Outcome<AssignmentResponse>.NotFound($"No existe la asignación '{id}'.");

    private sealed class Row
    {
        public required Assignment Assignment { get; init; }

        public required string DriverName { get; init; }

        public required string Plate { get; init; }

        public required string RouteName { get; init; }
    }
}