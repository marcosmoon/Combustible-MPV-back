namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Read-only view of the corporate directory (architecture §4.5).</summary>
public interface ICorporateDirectory
{
    Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken);

    /// <summary>Active administrators and users of a company; the drivers are chosen among them.</summary>
    Task<IReadOnlyList<CorporateUser>> ListUsersAsync(string companyExternalId, CancellationToken cancellationToken);

    /// <summary>Active corporate cards assigned to the users of a company.</summary>
    Task<IReadOnlyList<CorporateCard>> ListCardsAsync(string companyExternalId, CancellationToken cancellationToken);
}