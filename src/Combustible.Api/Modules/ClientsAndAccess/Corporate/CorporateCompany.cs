namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>A company that already exists in the corporate directory.</summary>
public record CorporateCompany(string ExternalId, string Name, string? Rfc = null, string? CountryCode = "MX");