using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.DriverHome;

public class DriverHomeService(AppDbContext db, CompanySettingsService companySettings)
{
    private const int CardDigitsShown = 4;

    /// <summary>The home of the driver signed in as <paramref name="appUserId"/>, who was already resolved to the company.</summary>
    public async Task<DriverHomeResponse> GetAsync(Guid companyId, string appUserId, CancellationToken cancellationToken)
    {
        var driver = await db.Set<Driver>().AsNoTracking().SingleAsync(d => d.AppUserId == appUserId, cancellationToken);
        var companyName = await db.Clients.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Name).SingleAsync(cancellationToken);
        var vehicle = await (from v in db.Set<Vehicle>().AsNoTracking()
                             join f in db.Set<FuelType>() on v.FuelTypeId equals f.Id
                             where v.Id == driver.VehicleId && v.IsActive
                             select new DriverHomeVehicle(v.Id, v.Plate, f.Name, v.TankLiters))
            .SingleOrDefaultAsync(cancellationToken);
        var deadlineDays = (await companySettings.GetAsync(companyId, cancellationToken)).TicketDeadlineDays;
        var pending = await (from l in db.Set<FuelLoad>().AsNoTracking()
                             join s in db.Set<FuelStation>() on l.FuelStationId equals s.Id
                             where l.DriverId == driver.Id && l.TicketUuid == null && l.Authorization == LoadAuthorization.Authorized
                             orderby l.LoadDate, l.LoadTime
                             select new { l.Id, l.LoadDate, l.LoadTime, s.Name, l.Liters, l.Amount })
            .ToListAsync(cancellationToken);

        var card = driver.CardNumber;
        return new DriverHomeResponse(
            driver.Name,
            companyName,
            vehicle,
            card is null ? null : card[^Math.Min(CardDigitsShown, card.Length)..],
            [.. pending.Select(l => new PendingTicketLoad(l.Id, l.LoadDate, l.LoadTime, l.Name, l.Liters, l.Amount, l.LoadDate.AddDays(deadlineDays)))]);
    }
}