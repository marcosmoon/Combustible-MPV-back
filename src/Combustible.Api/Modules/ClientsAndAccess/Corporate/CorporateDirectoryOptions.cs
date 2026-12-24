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

    public string CountryCode { get; set; } = "MX";

    public List<CorporateUserOptions> Users { get; set; } = [];
}

public sealed class CorporateUserOptions
{
    public string ExternalId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Email { get; set; }

    /// <summary>QR numbers of the corporate cards assigned to the user.</summary>
    public List<string> CardNumbers { get; set; } = [];
}