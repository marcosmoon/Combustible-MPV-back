using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Companies listed in configuration, for environments without the corporate database.</summary>
public sealed class ConfiguredCorporateDirectory(IOptions<CorporateDirectoryOptions> options) : ICorporateDirectory
{
    public Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken)
    {
        var companies = options.Value.Companies
            .Where(c => !string.IsNullOrWhiteSpace(c.ExternalId) && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new CorporateCompany(c.ExternalId.Trim(), c.Name.Trim()))
            .ToList();
        return Task.FromResult<IReadOnlyList<CorporateCompany>>(companies);
    }
}