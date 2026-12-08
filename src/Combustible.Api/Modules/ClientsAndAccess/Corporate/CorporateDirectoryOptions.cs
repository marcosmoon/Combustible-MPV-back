namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

public sealed class CorporateDirectoryOptions
{
    public const string SectionName = "CorporateDirectory";

    public List<CorporateCompanyOptions> Companies { get; set; } = [];
}

public sealed class CorporateCompanyOptions
{
    public string ExternalId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}