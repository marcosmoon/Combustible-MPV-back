using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Fleet.Vehicles;

[ApiController]
[Route("api/vehicles")]
[Authorize(Policy = Policies.CompanyScoped)]
public class VehiclesController(CurrentCompany currentCompany, VehicleService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<VehicleResponse>>> List(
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

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<VehicleResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        return problem ?? ToActionResult(await service.GetAsync(id, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<VehicleResponse>> Create(CreateVehicleRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.CreateAsync(request, companyId, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<VehicleResponse>> Update(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.UpdateSpecsAsync(id, request, cancellationToken));
    }

    private async Task<(Guid CompanyId, ObjectResult? Problem)> ResolveCompanyAsync(CancellationToken cancellationToken)
    {
        var resolution = await currentCompany.ResolveAsync(cancellationToken);
        if (resolution.Status == CurrentCompanyStatus.Resolved)
        {
            return (resolution.CompanyId, null);
        }

        var problem = resolution.Status switch
        {
            CurrentCompanyStatus.Missing => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Empresa no seleccionada",
                detail: "Selecciona una empresa para administrar sus vehículos."),
            CurrentCompanyStatus.Malformed => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Empresa inválida",
                detail: $"El encabezado {CurrentCompany.HeaderName} no es un identificador válido."),
            CurrentCompanyStatus.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Cliente no encontrado",
                detail: "La empresa seleccionada no está activada."),
            CurrentCompanyStatus.NotLinked => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Usuario sin empresa",
                detail: "Tu usuario no está ligado a una empresa activada."),
            _ => throw new InvalidOperationException("Unknown company resolution."),
        };
        return (default, problem);
    }

    private ActionResult<VehicleResponse> ToActionResult(Outcome<VehicleResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/vehicles/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Vehículo no encontrado", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            OutcomeStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "Vehículo duplicado", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}