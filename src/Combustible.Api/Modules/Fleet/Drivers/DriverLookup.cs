using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Drivers;

public enum DriverResolutionStatus
{
    Resolved,

    /// <summary>The card is unknown, is not assigned to a user, or its user is not marked as a driver.</summary>
    NoDriver,

    /// <summary>The driver has no usual vehicle, or it was deactivated.</summary>
    NoVehicle,
}

public sealed record DriverResolution(DriverResolutionStatus Status, Guid? DriverId = null, Guid? VehicleId = null);

/// <summary>Resolves card → corporate user → driver → usual vehicle for fuel loads (stories 27 and 29).</summary>
public class DriverLookup(AppDbContext db, ICorporateDirectory directory)
{
    /// <exception cref="CorporateDirectoryUnavailableException">The corporate directory could not be queried.</exception>
    public async Task<DriverResolution> ResolveByCardAsync(Guid companyId, string cardNumber, CancellationToken cancellationToken)
    {
        var companyExternalId = await db.Clients.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => c.ExternalId)
            .SingleAsync(cancellationToken);
        var number = cardNumber.Trim();
        var cards = await directory.ListCardsAsync(companyExternalId, cancellationToken);
        var userIds = cards.Where(c => c.CardNumber == number).Select(c => c.UserExternalId).Distinct().ToList();

        // The query filter limits the drivers to the company of the request. If a card is
        // assigned to several drivers, the oldest one wins so the result is always the same.
        var driver = await db.Set<Driver>().AsNoTracking()
            .Where(d => userIds.Contains(d.CorporateUserId))
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id)
            .Select(d => new { d.Id, d.VehicleId })
            .FirstOrDefaultAsync(cancellationToken);
        if (driver is null)
        {
            return new DriverResolution(DriverResolutionStatus.NoDriver);
        }

        var hasVehicle = driver.VehicleId is { } vehicleId
            && await db.Set<Vehicle>().AsNoTracking().AnyAsync(v => v.Id == vehicleId && v.IsActive, cancellationToken);
        return hasVehicle
            ? new DriverResolution(DriverResolutionStatus.Resolved, driver.Id, driver.VehicleId)
            : new DriverResolution(DriverResolutionStatus.NoVehicle, driver.Id);
    }
}