using Combustible.Api.Common.Auth;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

[ApiController]
[Route("api/clients")]
[Authorize(Policy = Policies.Superadmin)]
public class ClientsController(ClientService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ClientResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await service.ListAsync(cancellationToken));

    [HttpGet("available")]
    public async Task<ActionResult<IReadOnlyList<AvailableCompanyResponse>>> ListAvailable(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await service.ListAvailableAsync(cancellationToken));
        }
        catch (CorporateDirectoryUnavailableException)
        {
            return DirectoryUnavailable();
        }
    }

    [HttpPost]
    public async Task<ActionResult<ClientResponse>> Activate(ActivateClientRequest request, CancellationToken cancellationToken)
    {
        ActivateClientOutcome outcome;
        try
        {
            outcome = await service.ActivateAsync(request, cancellationToken);
        }
        catch (CorporateDirectoryUnavailableException)
        {
            return DirectoryUnavailable();
        }

        return outcome.Status switch
        {
            ActivateClientStatus.Created => StatusCode(StatusCodes.Status201Created, outcome.Client),
            ActivateClientStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            ActivateClientStatus.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Empresa ya activada",
                detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
    }

    [HttpGet("{id:guid}/settings")]
    public async Task<ActionResult<ClientSettingsResponse>> GetSettings(Guid id, CancellationToken cancellationToken)
    {
        var settings = await service.GetSettingsAsync(id, cancellationToken);
        if (settings is null)
        {
            return ClientNotFound(id);
        }

        return Ok(settings);
    }

    [HttpPut("{id:guid}/settings")]
    public async Task<ActionResult<ClientSettingsResponse>> UpdateSettings(
        Guid id,
        UpdateClientSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await service.UpdateSettingsAsync(id, request, cancellationToken);
        return outcome.Status switch
        {
            UpdateClientSettingsStatus.Updated => Ok(outcome.Settings),
            UpdateClientSettingsStatus.NotFound => ClientNotFound(id),
            UpdateClientSettingsStatus.Invalid => ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            }),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
    }

    private ObjectResult ClientNotFound(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Cliente no encontrado",
        detail: $"No existe el cliente '{id}'.");

    private ObjectResult DirectoryUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Corporativa no disponible",
        detail: "No se pudo consultar la corporativa. Intenta de nuevo más tarde.");
}