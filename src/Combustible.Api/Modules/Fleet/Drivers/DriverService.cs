using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Drivers;

public class DriverService(AppDbContext db, ICorporateDirectory directory, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public const string AlreadyDriverMessage = "Ese usuario ya es conductor de la empresa.";
    public const string CardTakenMessage = "Esa tarjeta ya está asignada a otro conductor de la empresa.";

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<IReadOnlyList<AvailableDriverResponse>> ListAvailableAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var users = await directory.ListUsersAsync(await ExternalIdAsync(companyId, cancellationToken), cancellationToken);
        var taken = (await db.Set<Driver>().AsNoTracking().Select(d => d.CorporateUserId).ToListAsync(cancellationToken)).ToHashSet();
        return users
            .Where(u => !taken.Contains(u.ExternalId))
            .OrderBy(u => u.Name)
            .Select(u => new AvailableDriverResponse(u.ExternalId, u.Name, u.Email))
            .ToList();
    }

    public async Task<IReadOnlyList<DriverResponse>> ListAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var drivers = await Rows().OrderBy(r => r.Driver.Name).ThenBy(r => r.Driver.Id).ToListAsync(cancellationToken);
        return await ToResponsesAsync(companyId, drivers, cancellationToken);
    }

    public async Task<Outcome<DriverResponse>> GetAsync(Guid companyId, Guid id, CancellationToken cancellationToken)
    {
        var row = await Rows().FirstOrDefaultAsync(r => r.Driver.Id == id, cancellationToken);
        return row is null ? NotFound(id) : Outcome<DriverResponse>.Ok(await ToResponseAsync(companyId, row, cancellationToken));
    }

    public async Task<Outcome<DriverResponse>> CreateAsync(
        CreateDriverRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var userId = request.CorporateUserId?.Trim();
        if (string.IsNullOrEmpty(userId))
        {
            return Invalid("corporateUserId", "El usuario es obligatorio.");
        }

        var users = await directory.ListUsersAsync(await ExternalIdAsync(companyId, cancellationToken), cancellationToken);
        var user = users.FirstOrDefault(u => u.ExternalId == userId);
        if (user is null)
        {
            return Invalid("corporateUserId", "El usuario no existe en la corporativa o no pertenece a la empresa.");
        }

        if (await db.Set<Driver>().AnyAsync(d => d.CorporateUserId == user.ExternalId, cancellationToken))
        {
            return Outcome<DriverResponse>.Conflict(AlreadyDriverMessage);
        }

        var driver = new Driver
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CorporateUserId = user.ExternalId,
            Name = user.Name,
            Email = user.Email,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };

        db.Add(driver);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<DriverResponse>.Conflict(AlreadyDriverMessage);
        }

        var row = await Rows().SingleAsync(r => r.Driver.Id == driver.Id, cancellationToken);
        return Outcome<DriverResponse>.Created(await ToResponseAsync(companyId, row, cancellationToken));
    }

    public async Task<Outcome<DriverResponse>> SetAssignmentAsync(
        Guid companyId,
        Guid id,
        SetDriverAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        var driver = await db.Set<Driver>().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return NotFound(id);
        }

        var errors = new Dictionary<string, string[]>();
        if (request.VehicleId is { } vehicleId)
        {
            // The vehicle query filter hides vehicles of other companies.
            var vehicle = await db.Set<Vehicle>().AsNoTracking().FirstOrDefaultAsync(v => v.Id == vehicleId, cancellationToken);
            if (vehicle is null)
            {
                errors["vehicleId"] = ["El vehículo no existe."];
            }
            else if (!vehicle.IsActive)
            {
                errors["vehicleId"] = ["El vehículo está dado de baja."];
            }
        }

        var cardNumber = string.IsNullOrWhiteSpace(request.CardNumber) ? null : request.CardNumber.Trim();
        if (cardNumber is not null)
        {
            var cards = await directory.ListCardsAsync(await ExternalIdAsync(companyId, cancellationToken), cancellationToken);
            if (!cards.Any(c => c.UserExternalId == driver.CorporateUserId && c.CardNumber == cardNumber))
            {
                errors["cardNumber"] = ["La tarjeta no pertenece al conductor o no está activa."];
            }
        }

        if (errors.Count > 0)
        {
            return Outcome<DriverResponse>.Invalid(errors);
        }

        if (cardNumber is not null
            && await db.Set<Driver>().AnyAsync(d => d.Id != driver.Id && d.CardNumber == cardNumber, cancellationToken))
        {
            return Outcome<DriverResponse>.Conflict(CardTakenMessage);
        }

        driver.VehicleId = request.VehicleId;
        driver.CardNumber = cardNumber;
        driver.UpdatedAt = timeProvider.GetUtcNow();
        driver.UpdatedBy = currentUser.Name;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return Outcome<DriverResponse>.Conflict(CardTakenMessage);
        }

        var row = await Rows().SingleAsync(r => r.Driver.Id == driver.Id, cancellationToken);
        return Outcome<DriverResponse>.Ok(await ToResponseAsync(companyId, row, cancellationToken));
    }

    private static Outcome<DriverResponse> NotFound(Guid id) =>
        Outcome<DriverResponse>.NotFound($"No existe el conductor '{id}'.");

    private static Outcome<DriverResponse> Invalid(string field, string message) =>
        Outcome<DriverResponse>.Invalid(new Dictionary<string, string[]> { [field] = [message] });

    private async Task<string> ExternalIdAsync(Guid companyId, CancellationToken cancellationToken) =>
        await db.Clients.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => c.ExternalId)
            .SingleAsync(cancellationToken);

    private async Task<DriverResponse> ToResponseAsync(Guid companyId, Row row, CancellationToken cancellationToken) =>
        (await ToResponsesAsync(companyId, [row], cancellationToken))[0];

    private async Task<IReadOnlyList<DriverResponse>> ToResponsesAsync(
        Guid companyId,
        IReadOnlyList<Row> rows,
        CancellationToken cancellationToken)
    {
        var companyExternalId = await ExternalIdAsync(companyId, cancellationToken);
        var cards = (await directory.ListCardsAsync(companyExternalId, cancellationToken))
            .ToLookup(c => c.UserExternalId, c => c.CardNumber);
        var activeUsers = (await directory.ListUsersAsync(companyExternalId, cancellationToken))
            .Select(u => u.ExternalId)
            .ToHashSet();
        return rows.Select(r =>
        {
            var numbers = cards[r.Driver.CorporateUserId].Order().ToList();
            var assigned = r.Driver.CardNumber;
            return new DriverResponse(
                r.Driver.Id,
                r.Driver.CorporateUserId,
                r.Driver.Name,
                r.Driver.Email,
                numbers,
                assigned,
                r.Driver.VehicleId,
                r.VehiclePlate,
                assigned is null || !numbers.Contains(assigned),
                r.Driver.VehicleId is null,
                !activeUsers.Contains(r.Driver.CorporateUserId),
                r.Driver.AppUserId is not null);
        }).ToList();
    }

    private IQueryable<Row> Rows() =>
        from d in db.Set<Driver>().AsNoTracking()
        join v in db.Set<Vehicle>() on d.VehicleId equals v.Id into vehicles
        from v in vehicles.DefaultIfEmpty()
        select new Row { Driver = d, VehiclePlate = v.Plate };

    private sealed class Row
    {
        public required Driver Driver { get; init; }

        public string? VehiclePlate { get; init; }
    }
}