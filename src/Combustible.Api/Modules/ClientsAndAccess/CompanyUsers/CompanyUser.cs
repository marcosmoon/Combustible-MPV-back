namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

/// <summary>Links a Keycloak user (token <c>sub</c>) to the activated client whose data they operate.</summary>
public class CompanyUser
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    /// <summary>Keycloak user id, the <c>sub</c> claim of the token.</summary>
    public required string ExternalUserId { get; init; }

    public required string Email { get; init; }

    /// <summary>Copy of the name given at creation, so lists do not depend on Keycloak.</summary>
    public required string Name { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}