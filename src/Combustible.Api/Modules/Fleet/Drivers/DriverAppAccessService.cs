using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Fleet.Drivers;

/// <summary>Creates and removes the mobile app account of a driver.</summary>
public class DriverAppAccessService(
    AppDbContext db,
    IIdentityProviderAdmin identityProvider,
    AuditLogService auditLog,
    ILogger<DriverAppAccessService> logger)
{
    public const string AlreadyHasAccessMessage = "El conductor ya tiene acceso a la app.";
    public const string EmailTakenMessage = "Ya existe un usuario con ese correo.";

    public async Task<Outcome<DriverAppAccessResponse>> GrantAsync(Guid id, CancellationToken cancellationToken)
    {
        var driver = await db.Set<Driver>().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return NotFound(id);
        }

        if (driver.AppUserId is not null)
        {
            return Outcome<DriverAppAccessResponse>.Conflict(AlreadyHasAccessMessage);
        }

        var email = driver.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email))
        {
            return Outcome<DriverAppAccessResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["email"] = ["El conductor no tiene correo en la corporativa."],
            });
        }

        // The corporate directory gives one full name; Keycloak asks for both parts.
        var parts = driver.Name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var password = TemporaryPassword.Generate();
        var creation = await identityProvider.CreateDriverAsync(
            new NewIdentityUser(email, parts[0], parts[^1], password),
            cancellationToken);
        if (creation.Status == IdentityUserCreationStatus.EmailTaken)
        {
            return Outcome<DriverAppAccessResponse>.Conflict(EmailTakenMessage);
        }

        driver.AppUserId = creation.ExternalUserId;
        auditLog.Record(driver.CompanyId, AuditAction.Created, nameof(Driver), driver.Id, $"Dio acceso a la app a {driver.Name}");
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Never leave a Keycloak account that is not linked to a driver.
            await DeleteQuietlyAsync(creation.ExternalUserId!);
            throw;
        }

        return Outcome<DriverAppAccessResponse>.Created(new DriverAppAccessResponse(email, password));
    }

    /// <summary>Removes the account; a driver without access is left as is.</summary>
    public async Task<Outcome<DriverAppAccessResponse>> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        var driver = await db.Set<Driver>().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return NotFound(id);
        }

        if (driver.AppUserId is { } userId)
        {
            await identityProvider.DeleteUserAsync(userId, cancellationToken);
            driver.AppUserId = null;
            auditLog.Record(driver.CompanyId, AuditAction.Removed, nameof(Driver), driver.Id, $"Quitó el acceso a la app a {driver.Name}");
            await db.SaveChangesAsync(cancellationToken);
        }

        return Outcome<DriverAppAccessResponse>.Ok(null!);
    }

    private static Outcome<DriverAppAccessResponse> NotFound(Guid id) =>
        Outcome<DriverAppAccessResponse>.NotFound($"No existe el conductor '{id}'.");

    private async Task DeleteQuietlyAsync(string userId)
    {
        try
        {
            await identityProvider.DeleteUserAsync(userId, CancellationToken.None);
        }
        catch (IdentityProviderUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not delete Keycloak user {UserId} after a failed link.", userId);
        }
    }
}