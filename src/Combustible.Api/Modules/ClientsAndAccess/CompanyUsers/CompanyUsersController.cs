using Combustible.Api.Common.Auth;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

[ApiController]
[Route("api/clients/{clientId:guid}/users")]
[Authorize(Policy = Policies.Superadmin)]
public class CompanyUsersController(CompanyUserService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CompanyUserResponse>>> List(Guid clientId, CancellationToken cancellationToken)
    {
        var users = await service.ListAsync(clientId, cancellationToken);
        return users is null ? ClientNotFound(clientId) : Ok(users);
    }

    [HttpPost]
    public async Task<ActionResult<CreatedCompanyUserResponse>> Create(
        Guid clientId,
        CreateCompanyUserRequest request,
        CancellationToken cancellationToken)
    {
        CreateCompanyUserOutcome outcome;
        try
        {
            outcome = await service.CreateAsync(clientId, request, cancellationToken);
        }
        catch (IdentityProviderUnavailableException)
        {
            return IdentityProviderUnavailable();
        }

        return outcome.Status switch
        {
            CreateCompanyUserStatus.Created => StatusCode(StatusCodes.Status201Created, outcome.User),
            CreateCompanyUserStatus.ClientNotFound => ClientNotFound(clientId),
            CreateCompanyUserStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            CreateCompanyUserStatus.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Usuario duplicado",
                detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
    }

    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Remove(Guid clientId, Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            return await service.RemoveAsync(clientId, userId, cancellationToken)
                ? NoContent()
                : Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Usuario no encontrado",
                    detail: "El usuario no está ligado a este cliente.");
        }
        catch (IdentityProviderUnavailableException)
        {
            return IdentityProviderUnavailable();
        }
    }

    private ObjectResult ClientNotFound(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Cliente no encontrado",
        detail: $"No existe el cliente '{id}'.");

    private ObjectResult IdentityProviderUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Keycloak no disponible",
        detail: "No se pudo administrar el usuario en Keycloak. Intenta de nuevo más tarde.");
}