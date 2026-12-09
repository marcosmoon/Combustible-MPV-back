namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

public record CompanyUserResponse(Guid Id, string Email, string Name, DateTimeOffset CreatedAt, string CreatedBy);

public record CreateCompanyUserRequest(string? Email, string? FirstName, string? LastName);

/// <summary>The temporary password is returned only here and is never stored.</summary>
public record CreatedCompanyUserResponse(Guid Id, string Email, string Name, string TemporaryPassword);

public enum CreateCompanyUserStatus
{
    Created,
    Invalid,
    Conflict,
    ClientNotFound,
}

public sealed record CreateCompanyUserOutcome(
    CreateCompanyUserStatus Status,
    CreatedCompanyUserResponse? User = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Message = null)
{
    public static CreateCompanyUserOutcome Created(CreatedCompanyUserResponse user) => new(CreateCompanyUserStatus.Created, user);

    public static CreateCompanyUserOutcome Invalid(IReadOnlyDictionary<string, string[]> errors) => new(CreateCompanyUserStatus.Invalid, Errors: errors);

    public static CreateCompanyUserOutcome Conflict(string message) => new(CreateCompanyUserStatus.Conflict, Message: message);

    public static CreateCompanyUserOutcome ClientNotFound() => new(CreateCompanyUserStatus.ClientNotFound);
}