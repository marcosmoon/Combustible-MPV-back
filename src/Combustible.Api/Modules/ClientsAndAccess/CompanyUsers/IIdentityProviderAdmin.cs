namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

public record NewIdentityUser(string Email, string FirstName, string LastName, string TemporaryPassword);

public enum IdentityUserCreationStatus
{
    Created,
    EmailTaken,
}

public sealed record IdentityUserCreation(IdentityUserCreationStatus Status, string? ExternalUserId = null)
{
    public static IdentityUserCreation Created(string externalUserId) => new(IdentityUserCreationStatus.Created, externalUserId);

    public static IdentityUserCreation EmailTaken() => new(IdentityUserCreationStatus.EmailTaken);
}

/// <summary>User administration in the identity provider (Keycloak). Behind an interface because it is external.</summary>
public interface IIdentityProviderAdmin
{
    /// <summary>Creates an enabled dispatcher that must change the temporary password at first login.</summary>
    Task<IdentityUserCreation> CreateDispatcherAsync(NewIdentityUser user, CancellationToken cancellationToken);

    /// <summary>The same as <see cref="CreateDispatcherAsync"/> with the driver role of the mobile app.</summary>
    Task<IdentityUserCreation> CreateDriverAsync(NewIdentityUser user, CancellationToken cancellationToken);

    /// <summary>Deletes the user, which frees the email for a new account. A missing user is ignored.</summary>
    Task DeleteUserAsync(string externalUserId, CancellationToken cancellationToken);

    /// <summary>Disables the user so they can no longer sign in. A missing user is ignored.</summary>
    Task DisableUserAsync(string externalUserId, CancellationToken cancellationToken);
}

public class IdentityProviderUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);