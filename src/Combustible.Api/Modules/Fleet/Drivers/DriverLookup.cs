using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Drivers;

public enum DriverResolutionStatus
{
    Resolved,

    /// <summary>No driver has the card assigned, or it is no longer an active card of that driver in the corporate directory.</summary>
    NoDriver,

    /// <summary>The driver has no usual vehicle, or it was deactivated.</summary>
    NoVehicle,
}

/// <summary>Driver name and vehicle plate travel with the ids so callers do not read the Fleet tables.</summary>
public sealed record DriverResolution(
    DriverResolutionStatus Status,
    Guid? DriverId = null,
    string? DriverName = null,
    Guid? VehicleId = null,
    string? VehiclePlate = null);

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

        // Only the card assigned to the driver counts; the user's other cards may be for payments.
        // The query filter limits the drivers to the company of the request, and the unique
        // index (CompanyId, CardNumber) guarantees at most one match.
        var driver = await db.Set<Driver>().AsNoTracking()
            .Where(d => d.CardNumber == number)
            .Select(d => new { d.Id, d.Name, d.CorporateUserId, d.VehicleId })
            .SingleOrDefaultAsync(cancellationToken);
        if (driver is null)
        {
            return new DriverResolution(DriverResolutionStatus.NoDriver);
        }

        var cards = await directory.ListCardsAsync(companyExternalId, cancellationToken);
        if (!cards.Any(c => c.CardNumber == number && c.UserExternalId == driver.CorporateUserId))
        {
            return new DriverResolution(DriverResolutionStatus.NoDriver);
        }

        var plate = driver.VehicleId is { } vehicleId
            ? await db.Set<Vehicle>().AsNoTracking()
                .Where(v => v.Id == vehicleId && v.IsActive)
                .Select(v => v.Plate)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        return plate is null
            ? new DriverResolution(DriverResolutionStatus.NoVehicle, driver.Id, driver.Name)
            : new DriverResolution(DriverResolutionStatus.Resolved, driver.Id, driver.Name, driver.VehicleId, plate);
    }
}