using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Fleet.Drivers;

[ApiController]
[Route("api/drivers")]
[Authorize(Policy = Policies.CompanyScoped)]
public class DriversController(CurrentCompany currentCompany, DriverService service)
    : CompanyScopedControllerBase(currentCompany, "sus conductores")
{
    [HttpGet]
    public Task<ActionResult<IReadOnlyList<DriverResponse>>> List(CancellationToken cancellationToken) =>
        RunAsync(service.ListAsync, cancellationToken);

    [HttpGet("available")]
    public Task<ActionResult<IReadOnlyList<AvailableDriverResponse>>> ListAvailable(CancellationToken cancellationToken) =>
        RunAsync(service.ListAvailableAsync, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<ActionResult<DriverResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        RunOutcomeAsync((companyId, ct) => service.GetAsync(companyId, id, ct), cancellationToken);

    [HttpPost]
    public Task<ActionResult<DriverResponse>> Create(CreateDriverRequest request, CancellationToken cancellationToken) =>
        RunOutcomeAsync((companyId, ct) => service.CreateAsync(request, companyId, ct), cancellationToken);

    [HttpPut("{id:guid}/assignment")]
    public Task<ActionResult<DriverResponse>> SetAssignment(Guid id, SetDriverAssignmentRequest request, CancellationToken cancellationToken) =>
        RunOutcomeAsync((companyId, ct) => service.SetAssignmentAsync(companyId, id, request, ct), cancellationToken);

    private Task<ActionResult<T>> RunAsync<T>(Func<Guid, CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        GuardAsync<T>(async (companyId, ct) => await action(companyId, ct), cancellationToken);

    private Task<ActionResult<DriverResponse>> RunOutcomeAsync(
        Func<Guid, CancellationToken, Task<Outcome<DriverResponse>>> action,
        CancellationToken cancellationToken) =>
        GuardAsync(async (companyId, ct) => ToActionResult(await action(companyId, ct)), cancellationToken);

    /// <summary>Resolves the company and maps an unavailable corporate directory to 503.</summary>
    private async Task<ActionResult<T>> GuardAsync<T>(
        Func<Guid, CancellationToken, Task<ActionResult<T>>> action,
        CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            return await action(companyId, cancellationToken);
        }
        catch (CorporateDirectoryUnavailableException)
        {
            return DirectoryUnavailable();
        }
    }

    private ObjectResult DirectoryUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Corporativa no disponible",
        detail: "No se pudo consultar la corporativa. Intenta de nuevo más tarde.");

    private ActionResult<DriverResponse> ToActionResult(Outcome<DriverResponse> outcome) =>
        outcome.Status switch
        {
            OutcomeStatus.Ok => outcome.Value!,
            OutcomeStatus.Created => Created($"/api/drivers/{outcome.Value!.Id}", outcome.Value),
            OutcomeStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Conductor no encontrado", detail: outcome.Message),
            OutcomeStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            OutcomeStatus.BadRequest => Problem(statusCode: StatusCodes.Status400BadRequest, title: "Solicitud inválida", detail: outcome.Message),
            OutcomeStatus.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: outcome.Message == DriverService.CardTakenMessage ? "Tarjeta ya asignada" : "Conductor duplicado",
                detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}