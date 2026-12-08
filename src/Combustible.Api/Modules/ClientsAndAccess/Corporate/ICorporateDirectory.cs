namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Read-only view of the corporate directory (architecture §4.5).</summary>
public interface ICorporateDirectory
{
    Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken);
}