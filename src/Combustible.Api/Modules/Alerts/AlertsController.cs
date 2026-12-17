using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.Alerts.ListAlerts;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Alerts;

[ApiController]
[Route("api/alerts")]
[Authorize(Policy = Policies.CompanyScoped)]
public class AlertsController(CurrentCompany currentCompany, AlertService service)
    : CompanyScopedControllerBase(currentCompany, "sus alertas")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AlertResponse>>> List(
        AlertReviewStatus? status,
        LoadCheckSeverity? severity,
        Guid? vehicleId,
        DateOnly? from,
        DateOnly? to,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.ListAsync(status, severity, vehicleId, from, to, page, pageSize, cancellationToken));
    }

    [HttpPut("{checkId:guid}/review")]
    public async Task<ActionResult<AlertResponse>> Review(Guid checkId, ReviewAlertRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.ReviewAsync(checkId, request, cancellationToken));
    }

    [HttpPut("{checkId:guid}/reopen")]
    public async Task<ActionResult<AlertResponse>> Reopen(Guid checkId, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.ReopenAsync(checkId, cancellationToken));
    }

    private ActionResult<T> ToActionResult<T>(Outcome<T> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Alerta no encontrada", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}