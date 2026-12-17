using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Fleet.Locations;

[ApiController]
[Route("api/locations")]
[Authorize(Policy = Policies.CompanyScoped)]
public class LocationsController(CurrentCompany currentCompany, LocationService service)
    : CompanyScopedControllerBase(currentCompany, "sus ubicaciones")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<LocationResponse>>> List(
        string? search,
        bool activeOnly = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return Ok(await service.ListAsync(search, activeOnly, page, pageSize, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<LocationResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.GetAsync(id, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<LocationResponse>> Create(SaveLocationRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.CreateAsync(request, companyId, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<LocationResponse>> Update(Guid id, SaveLocationRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.UpdateAsync(id, request, cancellationToken));
    }

    [HttpPut("{id:guid}/status")]
    public async Task<ActionResult<LocationResponse>> SetStatus(Guid id, SetLocationStatusRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.SetStatusAsync(id, request, cancellationToken));
    }

    private ActionResult<LocationResponse> ToActionResult(Outcome<LocationResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/locations/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Ubicación no encontrada", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}