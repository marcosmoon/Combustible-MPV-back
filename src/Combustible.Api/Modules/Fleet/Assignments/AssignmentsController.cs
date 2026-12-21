using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Fleet.Assignments;

[ApiController]
[Route("api/assignments")]
[Authorize(Policy = Policies.CompanyScoped)]
public class AssignmentsController(CurrentCompany currentCompany, AssignmentService service, AssignmentImportService importService)
    : CompanyScopedControllerBase(currentCompany, "sus asignaciones")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<AssignmentResponse>>> List(
        DateOnly? from,
        DateOnly? to,
        Guid? driverId,
        Guid? vehicleId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return Ok(await service.ListAsync(from, to, driverId, vehicleId, page, pageSize, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<AssignmentResponse>> Create(SaveAssignmentRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.CreateAsync(request, companyId, cancellationToken));
    }

    /// <summary>Imports a file of assignments (the CSV of the web or the TMS of the client); see <see cref="AssignmentImportService"/>.</summary>
    [HttpPost("batch")]
    public async Task<ActionResult<ImportAssignmentsResponse>> Import(ImportAssignmentsRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await importService.ImportAsync(request, companyId, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok
            ? outcome.Value!
            : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AssignmentResponse>> Update(Guid id, SaveAssignmentRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.UpdateAsync(id, request, cancellationToken));
    }

    [HttpPut("{id:guid}/odometer")]
    public async Task<ActionResult<AssignmentResponse>> SetOdometer(Guid id, SetOdometerRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.SetOdometerAsync(id, request, companyId, cancellationToken));
    }

    private ActionResult<AssignmentResponse> ToActionResult(Outcome<AssignmentResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/assignments/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Asignación no encontrada", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}