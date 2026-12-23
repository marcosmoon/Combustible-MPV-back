using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.Fleet.RouteProvider;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Combustible.Api.Modules.Fleet.Routes;

[ApiController]
[Route("api/routes")]
[Authorize(Policy = Policies.CompanyScoped)]
public class RoutesController(CurrentCompany currentCompany, RouteService service, RouteEstimator estimator, IConfiguration configuration)
    : CompanyScopedControllerBase(currentCompany, "sus rutas")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<RouteResponse>>> List(
        string? search,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return Ok(await service.ListAsync(search, page, pageSize, cancellationToken));
    }

    [HttpGet("map-config")]
    public ActionResult<MapConfigResponse> MapConfig() =>
        new MapConfigResponse(configuration["RouteProvider:Google:BrowserKey"]);

    /// <summary>Calculates legs, tolls and fuel estimate without saving.</summary>
    [HttpPost("preview")]
    [EnableRateLimiting(RouteProviderRateLimit.Policy)]
    public async Task<ActionResult<RoutePreviewResponse>> Preview(RoutePreviewRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await estimator.PreviewAsync(request, companyId, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok
            ? outcome.Value!
            : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
    }

    /// <summary>Different ways between two locations of a route being edited.</summary>
    [HttpPost("alternatives")]
    [EnableRateLimiting(RouteProviderRateLimit.Policy)]
    public async Task<ActionResult<IReadOnlyList<RouteLegResponse>>> Alternatives(AlternativesRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await estimator.AlternativesAsync(request, companyId, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok
            ? Ok(outcome.Value)
            : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
    }

    /// <summary>Suggested order of the stops of a route that is being edited.</summary>
    [HttpPost("sort-stops")]
    public async Task<ActionResult<SortStopsResponse>> SortStops(SortStopsRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? (ActionResult<SortStopsResponse>)await estimator.SortStopsAsync(request, cancellationToken);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RouteResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.GetAsync(id, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<RouteResponse>> Create(SaveRouteRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.CreateAsync(request, companyId, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RouteResponse>> Update(Guid id, SaveRouteRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.UpdateAsync(id, request, companyId, cancellationToken));
    }

    [HttpPut("{id:guid}/status")]
    public async Task<ActionResult<RouteResponse>> SetStatus(Guid id, SetRouteStatusRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.SetStatusAsync(id, request, cancellationToken));
    }

    private ActionResult<RouteResponse> ToActionResult(Outcome<RouteResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/routes/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Ruta no encontrada", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}