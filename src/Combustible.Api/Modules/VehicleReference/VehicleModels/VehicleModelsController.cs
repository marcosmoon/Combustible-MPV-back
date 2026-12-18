using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

[ApiController]
[Authorize(Policy = Policies.CompanyScoped)]
[Route("api/vehicle-models")]
public class VehicleModelsController(VehicleModelService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<VehicleModelResponse>>> List(
        string? search,
        VehicleModelOrigin? origin,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        await service.ListAsync(search, origin, page, pageSize, cancellationToken);

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<VehicleModelResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        ToActionResult(await service.GetAsync(id, cancellationToken));

    [Authorize(Policy = Policies.Superadmin)]
    [HttpPost("from-conuee")]
    public async Task<ActionResult<VehicleModelResponse>> CreateFromConuee(CreateFromConueeRequest request, CancellationToken cancellationToken) =>
        ToActionResult(await service.CreateFromConueeAsync(request, cancellationToken));

    [Authorize(Policy = Policies.Superadmin)]
    [HttpPost]
    public async Task<ActionResult<VehicleModelResponse>> CreateManual(VehicleModelRequest request, CancellationToken cancellationToken) =>
        ToActionResult(await service.CreateManualAsync(request, cancellationToken));

    [Authorize(Policy = Policies.Superadmin)]
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<VehicleModelResponse>> Update(Guid id, VehicleModelRequest request, CancellationToken cancellationToken) =>
        ToActionResult(await service.UpdateAsync(id, request, cancellationToken));

    private ActionResult<VehicleModelResponse> ToActionResult(Outcome<VehicleModelResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/vehicle-models/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Modelo no encontrado", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            OutcomeStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "Modelo duplicado", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}