using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.FuelLoads.ListLoads;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.FuelLoads.CaptureLoad;

[ApiController]
[Route("api/fuel-loads")]
[Authorize(Policy = Policies.CompanyScoped)]
public class FuelLoadsController(CurrentCompany currentCompany, FuelLoadService service, FuelLoadListService listService)
    : CompanyScopedControllerBase(currentCompany, "sus cargas")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<FuelLoadResponse>>> List(
        Guid? vehicleId,
        bool onlyAlerts = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await listService.ListAsync(vehicleId, onlyAlerts, page, pageSize, cancellationToken);
        return outcome.Status == OutcomeStatus.NotFound
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Vehículo no encontrado", detail: outcome.Message)
            : Ok(outcome.Value);
    }

    [HttpPost]
    public async Task<ActionResult<FuelLoadResponse>> Capture(
        CaptureFuelLoadRequest request,
        CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            return ToActionResult(await service.CaptureAsync(request, companyId, cancellationToken));
        }
        catch (CorporateDirectoryUnavailableException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Corporativa no disponible",
                detail: "No se pudo consultar la corporativa. Intenta de nuevo más tarde.");
        }
    }

    private ActionResult<FuelLoadResponse> ToActionResult(Outcome<FuelLoadResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Created => StatusCode(StatusCodes.Status201Created, outcome.Value),
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Carga no encontrada", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            OutcomeStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "Carga duplicada", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}