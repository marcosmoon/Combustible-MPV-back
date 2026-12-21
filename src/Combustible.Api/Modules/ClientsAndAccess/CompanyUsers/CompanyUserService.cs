using System.Net.Mail;

using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

public class CompanyUserService(
    AppDbContext db,
    IIdentityProviderAdmin identityProvider,
    ICurrentUser currentUser,
    AuditLogService auditLog,
    TimeProvider timeProvider,
    ILogger<CompanyUserService> logger)
{
    public const string DuplicateEmailMessage = "Ya existe un usuario con ese correo.";

    private const int MaxEmailLength = 256;
    private const int MaxNamePartLength = 100;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<IReadOnlyList<CompanyUserResponse>?> ListAsync(Guid clientId, CancellationToken cancellationToken)
    {
        if (!await ClientExistsAsync(clientId, cancellationToken))
        {
            return null;
        }

        return await db.Set<CompanyUser>()
            .AsNoTracking()
            .Where(u => u.CompanyId == clientId)
            .OrderBy(u => u.Name).ThenBy(u => u.Email)
            .Select(u => new CompanyUserResponse(u.Id, u.Email, u.Name, u.CreatedAt, u.CreatedBy))
            .ToListAsync(cancellationToken);
    }

    public async Task<CreateCompanyUserOutcome> CreateAsync(
        Guid clientId,
        CreateCompanyUserRequest request,
        CancellationToken cancellationToken)
    {
        if (!await ClientExistsAsync(clientId, cancellationToken))
        {
            return CreateCompanyUserOutcome.ClientNotFound();
        }

        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var firstName = request.FirstName?.Trim() ?? string.Empty;
        var lastName = request.LastName?.Trim() ?? string.Empty;
        var errors = Validate(email, firstName, lastName);
        if (errors.Count > 0)
        {
            return CreateCompanyUserOutcome.Invalid(errors);
        }

        if (await db.Set<CompanyUser>().AnyAsync(u => u.Email == email, cancellationToken))
        {
            return CreateCompanyUserOutcome.Conflict(DuplicateEmailMessage);
        }

        var password = TemporaryPassword.Generate();
        var creation = await identityProvider.CreateDispatcherAsync(
            new NewIdentityUser(email, firstName, lastName, password),
            cancellationToken);
        if (creation.Status == IdentityUserCreationStatus.EmailTaken)
        {
            return CreateCompanyUserOutcome.Conflict(DuplicateEmailMessage);
        }

        var user = new CompanyUser
        {
            Id = Guid.NewGuid(),
            CompanyId = clientId,
            ExternalUserId = creation.ExternalUserId!,
            Email = email,
            Name = $"{firstName} {lastName}",
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };
        db.Add(user);
        auditLog.Record(clientId, AuditAction.Created, nameof(CompanyUser), user.Id, $"Dio de alta al usuario {user.Email}", after: AuditedUser.From(user));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Never leave a Keycloak account that is not linked to a company.
            await DisableQuietlyAsync(user.ExternalUserId);
            if (ex is DbUpdateException { InnerException: SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation } })
            {
                return CreateCompanyUserOutcome.Conflict(DuplicateEmailMessage);
            }

            throw;
        }

        return CreateCompanyUserOutcome.Created(new CreatedCompanyUserResponse(user.Id, user.Email, user.Name, password));
    }

    /// <summary>Unlinks the user from the company and disables them in Keycloak. Returns false when not found.</summary>
    public async Task<bool> RemoveAsync(Guid clientId, Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Set<CompanyUser>()
            .SingleOrDefaultAsync(u => u.Id == userId && u.CompanyId == clientId, cancellationToken);
        if (user is null)
        {
            return false;
        }

        await identityProvider.DisableUserAsync(user.ExternalUserId, cancellationToken);
        db.Remove(user);
        auditLog.Record(clientId, AuditAction.Removed, nameof(CompanyUser), user.Id, $"Quitó al usuario {user.Email}", before: AuditedUser.From(user));
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>What the change log keeps of a user: name, email and role only, never the Keycloak id or credentials.</summary>
    private sealed record AuditedUser(string Name, string Email, string Role)
    {
        public static AuditedUser From(CompanyUser user) => new(user.Name, user.Email, Roles.Dispatcher);
    }

    private Task<bool> ClientExistsAsync(Guid clientId, CancellationToken cancellationToken) =>
        db.Set<Client>().AnyAsync(c => c.Id == clientId, cancellationToken);

    private async Task DisableQuietlyAsync(string externalUserId)
    {
        try
        {
            await identityProvider.DisableUserAsync(externalUserId, CancellationToken.None);
        }
        catch (IdentityProviderUnavailableException ex)
        {
            logger.LogWarning(ex, "Could not disable Keycloak user {UserId} after a failed link.", externalUserId);
        }
    }

    private static Dictionary<string, string[]> Validate(string email, string firstName, string lastName)
    {
        var errors = new Dictionary<string, string[]>();
        if (email.Length == 0)
        {
            errors["email"] = ["Captura el correo."];
        }
        else if (email.Length > MaxEmailLength || !IsEmail(email))
        {
            errors["email"] = ["Captura un correo válido."];
        }

        CheckNamePart(errors, "firstName", firstName, "el nombre");
        CheckNamePart(errors, "lastName", lastName, "los apellidos");
        return errors;
    }

    private static void CheckNamePart(Dictionary<string, string[]> errors, string field, string value, string label)
    {
        if (value.Length == 0)
        {
            errors[field] = [$"Captura {label}."];
        }
        else if (value.Length > MaxNamePartLength)
        {
            errors[field] = [$"{char.ToUpperInvariant(label[0])}{label[1..]} no puede tener más de {MaxNamePartLength} caracteres."];
        }
    }

    private static bool IsEmail(string value) =>
        MailAddress.TryCreate(value, out var address)
        && address.Address == value
        && address.Host.Contains('.');
}