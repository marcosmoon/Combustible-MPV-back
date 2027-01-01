using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Fleet.Drivers;

[ApiController]
[Route("api/drivers/{id:guid}/app-access")]
[Authorize(Policy = Policies.CompanyScoped)]
public class DriverAppAccessController(CurrentCompany currentCompany, DriverAppAccessService service)
    : CompanyScopedControllerBase(currentCompany, "sus conductores")
{
    [HttpPost]
    public Task<ActionResult<DriverAppAccessResponse>> Grant(Guid id, CancellationToken cancellationToken) =>
        RunAsync(ct => service.GrantAsync(id, ct), cancellationToken);

    [HttpDelete]
    public Task<ActionResult<DriverAppAccessResponse>> Revoke(Guid id, CancellationToken cancellationToken) =>
        RunAsync(ct => service.RevokeAsync(id, ct), cancellationToken);

    private async Task<ActionResult<DriverAppAccessResponse>> RunAsync(
        Func<CancellationToken, Task<Outcome<DriverAppAccessResponse>>> action,
        CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        Outcome<DriverAppAccessResponse> outcome;
        try
        {
            outcome = await action(cancellationToken);
        }
        catch (IdentityProviderUnavailableException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Keycloak no disponible",
                detail: "No se pudo administrar el usuario en Keycloak. Intenta de nuevo más tarde.");
        }

        return outcome.Status switch
        {
            OutcomeStatus.Created => StatusCode(StatusCodes.Status201Created, outcome.Value),
            OutcomeStatus.Ok => NoContent(),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Conductor no encontrado", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "No se pudo dar acceso", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
    }
}