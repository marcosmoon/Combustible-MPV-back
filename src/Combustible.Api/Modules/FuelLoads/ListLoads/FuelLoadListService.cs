using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.ListLoads;

public class FuelLoadListService(AppDbContext db)
{
    private const int MaxPageSize = 100;

    public async Task<Outcome<PagedResponse<FuelLoadResponse>>> ListAsync(
        Guid? vehicleId,
        bool onlyAlerts,
        LoadAuthorization? authorization,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (vehicleId is { } id && !await db.Set<Vehicle>().AnyAsync(v => v.Id == id, cancellationToken))
        {
            return Outcome<PagedResponse<FuelLoadResponse>>.NotFound($"No existe el vehículo '{id}'.");
        }

        var query = Rows();
        if (vehicleId is { } filterId)
        {
            query = query.Where(r => r.Load.VehicleId == filterId);
        }

        if (authorization is { } filterAuthorization)
        {
            query = query.Where(r => r.Load.Authorization == filterAuthorization);
        }

        if (onlyAlerts)
        {
            query = query.Where(r => db.Set<LoadCheck>()
                .Any(c => c.FuelLoadId == r.Load.Id && c.Result == LoadCheckResult.Alert));
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(r => r.Load.LoadDate)
            .ThenByDescending(r => r.Load.LoadTime)
            .ThenByDescending(r => r.Load.CreatedAt)
            .ThenBy(r => r.Load.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var loadIds = rows.Select(r => r.Load.Id).ToList();
        var checksByLoad = (await db.Set<LoadCheck>()
                .AsNoTracking()
                .Where(c => loadIds.Contains(c.FuelLoadId))
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.FuelLoadId);
        var alertIds = await AlertChecks.Listed(db).Where(c => loadIds.Contains(c.FuelLoadId)).Select(c => c.Id).ToHashSetAsync(cancellationToken);

        return Outcome<PagedResponse<FuelLoadResponse>>.Ok(new PagedResponse<FuelLoadResponse>(
            rows.Select(r => ToResponse(r, checksByLoad[r.Load.Id], alertIds)).ToList(),
            page,
            pageSize,
            total));
    }

    /// <summary>One load of the company with its checks; <c>null</c> when it does not exist or belongs to another company.</summary>
    public async Task<FuelLoadResponse?> GetAsync(Guid loadId, CancellationToken cancellationToken)
    {
        var row = await Rows().Where(r => r.Load.Id == loadId).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var checks = await db.Set<LoadCheck>().AsNoTracking().Where(c => c.FuelLoadId == loadId).ToListAsync(cancellationToken);
        var alerts = await AlertChecks.Listed(db).Where(c => c.FuelLoadId == loadId).Select(c => c.Id).ToHashSetAsync(cancellationToken);
        return ToResponse(row, checks, alerts);
    }

    private static FuelLoadResponse ToResponse(Row row, IEnumerable<LoadCheck> checks, IReadOnlySet<Guid> alertIds) => new(
        row.Load.Id,
        row.Load.CardNumber,
        row.Load.FuelStationId,
        row.StationName,
        row.Load.LoadDate,
        row.Load.LoadTime,
        row.Load.Amount,
        row.Load.PricePerLiter,
        row.Load.Liters,
        row.Load.Odometer,
        row.Load.RouteKm,
        row.Load.TicketUuid,
        row.Load.TicketAmount,
        row.Load.TicketUuid is not null,
        row.Load.FaceMatch,
        row.Load.GpsOnStation,
        row.Load.OdometerPhoto,
        row.Load.Authorization,
        row.Load.DriverId,
        row.DriverName,
        row.Load.VehicleId,
        row.VehiclePlate,
        FuelLoadLinkRules.Of(row.Load.DriverId, row.Load.VehicleId),
        LoadCheckRules.Evaluation(checks.Select(c => c.Result)),
        LoadCheckRules.AmountCapOf(checks),
        checks.Count(c => c.Result == LoadCheckResult.Alert),
        LoadCheckRules.ToResponses(checks, alertIds),
        row.Load.VehicleCorrected,
        row.Load.ReleasedAt,
        row.Load.ReleasedBy,
        row.Load.ReleaseReason);

    private IQueryable<Row> Rows() =>
        from l in db.Set<FuelLoad>().AsNoTracking()
        join s in db.Set<FuelStation>() on l.FuelStationId equals s.Id
        join d in db.Set<Driver>() on l.DriverId equals d.Id into drivers
        from d in drivers.DefaultIfEmpty()
        join v in db.Set<Vehicle>() on l.VehicleId equals v.Id into vehicles
        from v in vehicles.DefaultIfEmpty()
        select new Row { Load = l, StationName = s.Name, DriverName = d.Name, VehiclePlate = v.Plate };

    private sealed class Row
    {
        public required FuelLoad Load { get; init; }

        public required string StationName { get; init; }

        public string? DriverName { get; init; }

        public string? VehiclePlate { get; init; }
    }
}