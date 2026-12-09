namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>A user of a company in the corporate directory (administrator or regular user).</summary>
public record CorporateUser(string ExternalId, string Name, string? Email);

/// <summary>A corporate card (identified by its QR number) assigned to a corporate user.</summary>
public record CorporateCard(string UserExternalId, string CardNumber);