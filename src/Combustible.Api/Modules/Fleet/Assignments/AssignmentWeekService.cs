using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Assignments;

/// <summary>
/// One day of a driver (<c>Substitution</c> when the driver covers someone else's usual vehicle). Without an assignment the cell is free; <c>Note</c> says «Sustituye a Marta» when the driver
/// covers the usual vehicle of another one, or «Libre, la cubre Sofía» when someone else drives the usual vehicle.
/// </summary>
public record WeekCell(
    DateOnly Date,
    Guid? AssignmentId,
    Guid? VehicleId,
    string? VehiclePlate,
    Guid? RouteId,
    string? RouteName,
    bool Closed,
    bool Substitution,
    string? Note);

public record WeekDriver(Guid DriverId, string DriverName, Guid? UsualVehicleId, string? UsualPlate, IReadOnlyList<WeekCell> Days);

public record WeekResponse(DateOnly From, DateOnly To, IReadOnlyList<WeekDriver> Drivers);

public record WeekDriverData(Guid Id, string Name, Guid? VehicleId);

public record WeekAssignmentData(Guid Id, DateOnly Date, Guid DriverId, Guid VehicleId, Guid RouteId, bool Closed);

/// <summary>The week (Monday to Sunday) of every driver of the company, built from their assignments.</summary>
public class AssignmentWeekService(AppDbContext db)
{
    public async Task<WeekResponse> GetAsync(DateOnly anyDayOfTheWeek, CancellationToken cancellationToken)
    {
        var monday = MondayOf(anyDayOfTheWeek);
        var sunday = monday.AddDays(6);
        var drivers = await db.Set<Driver>().AsNoTracking()
            .OrderBy(d => d.Name)
            .Select(d => new WeekDriverData(d.Id, d.Name, d.VehicleId))
            .ToListAsync(cancellationToken);
        var assignments = await db.Set<Assignment>().AsNoTracking()
            .Where(a => a.Date >= monday && a.Date <= sunday)
            .Select(a => new WeekAssignmentData(a.Id, a.Date, a.DriverId, a.VehicleId, a.RouteId, a.OdometerEnd != null))
            .ToListAsync(cancellationToken);
        var plates = await db.Set<Vehicle>().AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Plate, cancellationToken);
        var routes = await db.Set<FleetRoute>().AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        return Build(monday, drivers, assignments, plates, routes);
    }

    public static DateOnly MondayOf(DateOnly date) =>
        date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static WeekResponse Build(
        DateOnly monday,
        IReadOnlyList<WeekDriverData> drivers,
        IReadOnlyList<WeekAssignmentData> assignments,
        IReadOnlyDictionary<Guid, string> plates,
        IReadOnlyDictionary<Guid, string> routes)
    {
        var names = drivers.ToDictionary(d => d.Id, d => d.Name);
        var rows = drivers.Select(driver =>
        {
            var days = Enumerable.Range(0, 7).Select(offset =>
            {
                var date = monday.AddDays(offset);
                var own = assignments.FirstOrDefault(a => a.Date == date && a.DriverId == driver.Id);
                return own is null ? FreeCell(driver, date) : AssignedCell(driver, own);
            }).ToList();
            return new WeekDriver(driver.Id, driver.Name, driver.VehicleId, driver.VehicleId is { } v ? plates.GetValueOrDefault(v) : null, days);
        }).ToList();

        return new WeekResponse(monday, monday.AddDays(6), rows);

        WeekCell FreeCell(WeekDriverData driver, DateOnly date)
        {
            var cover = driver.VehicleId is { } usual
                ? assignments.FirstOrDefault(a => a.Date == date && a.VehicleId == usual && a.DriverId != driver.Id)
                : null;
            return new WeekCell(
                date, null, null, null, null, null, false, false,
                cover is not null ? $"Libre, la cubre {names.GetValueOrDefault(cover.DriverId)}" : null);
        }

        WeekCell AssignedCell(WeekDriverData driver, WeekAssignmentData assignment)
        {
            var titular = assignment.VehicleId != driver.VehicleId
                ? drivers.FirstOrDefault(d => d.VehicleId == assignment.VehicleId && d.Id != driver.Id)
                : null;
            return new WeekCell(
                assignment.Date,
                assignment.Id,
                assignment.VehicleId,
                plates.GetValueOrDefault(assignment.VehicleId),
                assignment.RouteId,
                routes.GetValueOrDefault(assignment.RouteId),
                assignment.Closed,
                titular is not null,
                titular is not null ? $"Sustituye a {titular.Name}" : null);
        }
    }
}