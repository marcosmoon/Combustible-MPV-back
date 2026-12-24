using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>Companies, users and cards listed in configuration, for environments without the corporate database.</summary>
public sealed class ConfiguredCorporateDirectory(IOptions<CorporateDirectoryOptions> options) : ICorporateDirectory
{
    public Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken)
    {
        var companies = options.Value.Companies
            .Where(c => !string.IsNullOrWhiteSpace(c.ExternalId) && !string.IsNullOrWhiteSpace(c.Name))
            .Select(c => new CorporateCompany(c.ExternalId.Trim(), c.Name.Trim(), CountryCode: c.CountryCode.Trim()))
            .ToList();
        return Task.FromResult<IReadOnlyList<CorporateCompany>>(companies);
    }

    public Task<IReadOnlyList<CorporateUser>> ListUsersAsync(string companyExternalId, CancellationToken cancellationToken)
    {
        var users = UsersOf(companyExternalId)
            .Select(u => new CorporateUser(u.ExternalId.Trim(), u.Name.Trim(), u.Email?.Trim()))
            .ToList();
        return Task.FromResult<IReadOnlyList<CorporateUser>>(users);
    }

    public Task<IReadOnlyList<CorporateCard>> ListCardsAsync(string companyExternalId, CancellationToken cancellationToken)
    {
        var cards = UsersOf(companyExternalId)
            .SelectMany(u => u.CardNumbers
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => new CorporateCard(u.ExternalId.Trim(), n.Trim())))
            .ToList();
        return Task.FromResult<IReadOnlyList<CorporateCard>>(cards);
    }

    private IEnumerable<CorporateUserOptions> UsersOf(string companyExternalId) =>
        options.Value.Companies
            .Where(c => string.Equals(c.ExternalId.Trim(), companyExternalId, StringComparison.OrdinalIgnoreCase))
            .SelectMany(c => c.Users)
            .Where(u => !string.IsNullOrWhiteSpace(u.ExternalId) && !string.IsNullOrWhiteSpace(u.Name));
}