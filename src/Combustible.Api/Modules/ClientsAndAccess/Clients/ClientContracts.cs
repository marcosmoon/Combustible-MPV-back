namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public record ClientResponse(Guid Id, string ExternalId, string Name, DateTimeOffset ActivatedAt);

public record AvailableCompanyResponse(string ExternalId, string Name, string? Rfc);

public record ActivateClientRequest(string? ExternalId);

public enum ActivateClientStatus
{
    Created,
    Invalid,
    Conflict,
}

public sealed record ActivateClientOutcome(
    ActivateClientStatus Status,
    ClientResponse? Client = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Message = null)
{
    public static ActivateClientOutcome Created(ClientResponse client) => new(ActivateClientStatus.Created, client);

    public static ActivateClientOutcome Invalid(IReadOnlyDictionary<string, string[]> errors) => new(ActivateClientStatus.Invalid, Errors: errors);

    public static ActivateClientOutcome Conflict(string message) => new(ActivateClientStatus.Conflict, Message: message);
}