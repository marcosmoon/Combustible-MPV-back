namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

/// <summary>A corporate company activated to use the fuel service.</summary>
public class Client
{
    public Guid Id { get; init; }

    /// <summary>Identifier of the company in the corporate directory.</summary>
    public required string ExternalId { get; init; }

    /// <summary>Copy of the corporate name so lists do not depend on the directory.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// ISO 3166-1 alpha-2 country of operation, copied from the corporate directory at activation. It never changes
    /// afterwards, so the rules applied to past operations are not reinterpreted.
    /// </summary>
    public string CountryCode { get; init; } = SupportedCountries.Mexico;

    public DateTimeOffset ActivatedAt { get; init; }

    public required string ActivatedBy { get; init; }
}