using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Csv;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.FuelLoads.ImportLoads;
using Combustible.Api.Modules.FuelLoads.ListLoads;
using Combustible.Api.Modules.FuelLoads.TicketControls;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.FuelLoads.CaptureLoad;

[ApiController]
[Route("api/fuel-loads")]
[Authorize(Policy = Policies.CompanyScoped)]
public class FuelLoadsController(CurrentCompany currentCompany, FuelLoadService service, FuelLoadListService listService, AttachTicketService attachTicketService, FuelLoadImportService importService)
    : CompanyScopedControllerBase(currentCompany, "sus cargas")
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<FuelLoadResponse>>> List(
        Guid? vehicleId,
        bool onlyAlerts = false,
        LoadAuthorization? authorization = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await listService.ListAsync(vehicleId, onlyAlerts, authorization, page, pageSize, cancellationToken);
        return outcome.Status == OutcomeStatus.NotFound
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Vehículo no encontrado", detail: outcome.Message)
            : Ok(outcome.Value);
    }

    /// <summary>The same list as <c>GET /api/fuel-loads</c> with the same filters, as a CSV file (up to 10,000 rows).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(
        Guid? vehicleId,
        bool onlyAlerts = false,
        LoadAuthorization? authorization = null,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var first = await listService.ListAsync(vehicleId, onlyAlerts, authorization, 1, 1, cancellationToken);
        if (first.Status == OutcomeStatus.NotFound)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Vehículo no encontrado", detail: first.Message);
        }

        var loads = await CsvExport.AllPagesAsync(async (page, size) =>
            (await listService.ListAsync(vehicleId, onlyAlerts, authorization, page, size, cancellationToken)).Value!);
        return CsvExport.ToFile(
            "cargas.csv",
            ["Fecha", "Hora", "Placa", "Conductor", "Estación", "Tarjeta", "Importe", "Precio por litro", "Litros", "Odómetro", "Km de ruta", "UUID del ticket", "Autorización", "Evaluación", "Alertas"],
            loads.Select(l => (IReadOnlyList<object?>)
            [
                l.LoadDate, l.LoadTime, l.VehiclePlate, l.DriverName, l.FuelStationName, l.CardNumber, l.Amount, l.PricePerLiter,
                l.Liters, l.Odometer, l.RouteKm, l.TicketUuid, l.ReleasedAt is null ? ExportLabels.Authorization(l.Authorization) : "Liberada", ExportLabels.Evaluation(l.Evaluation), l.AlertCount,
            ]));
    }

    /// <summary>One load with every control, its values, formula and review state (the cap calculation lives in the amount cap values).</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FuelLoadResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var load = await listService.GetAsync(id, cancellationToken);
        return load is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Carga no encontrada", detail: $"No existe la carga '{id}'.")
            : load;
    }

    [HttpPost]
    public Task<ActionResult<FuelLoadResponse>> Capture(
        CaptureFuelLoadRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(service.CaptureAsync, request, cancellationToken);

    /// <summary>Imports a file of loads through the capture, row by row; see <see cref="FuelLoadImportService"/>.</summary>
    [HttpPost("batch")]
    public async Task<ActionResult<ImportFuelLoadsResponse>> Import(ImportFuelLoadsRequest request, CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            var outcome = await importService.ImportAsync(request, companyId, cancellationToken);
            return outcome.Status == OutcomeStatus.Ok
                ? outcome.Value!
                : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
                {
                    Title = "Hay datos inválidos.",
                    Status = StatusCodes.Status400BadRequest,
                });
        }
        catch (CorporateDirectoryUnavailableException)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Corporativa no disponible",
                detail: "No se pudo consultar la corporativa. Las cargas anteriores a este error ya se guardaron; vuelve a importar el archivo para continuar.");
        }
    }

    /// <summary>Attaches the CFDI ticket of a load captured without one and re-evaluates its ticket controls.</summary>
    [HttpPut("{id:guid}/ticket")]
    public async Task<ActionResult<FuelLoadResponse>> AttachTicket(
        Guid id,
        AttachTicketRequest request,
        CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await attachTicketService.AttachAsync(id, request, cancellationToken));
    }

    /// <summary>Moves a load to another vehicle and re-evaluates the controls of both vehicles.</summary>
    [HttpPut("{id:guid}/vehicle")]
    public async Task<ActionResult<FuelLoadResponse>> CorrectVehicle(
        Guid id,
        CorrectVehicleRequest request,
        CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.CorrectVehicleAsync(id, request, cancellationToken));
    }

    /// <summary>Authorizes by hand an unauthorized load, with a reason, and reconciles it.</summary>
    [HttpPut("{id:guid}/release")]
    public async Task<ActionResult<FuelLoadResponse>> Release(
        Guid id,
        ReleaseLoadRequest request,
        CancellationToken cancellationToken)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return ToActionResult(await service.ReleaseAsync(id, request, cancellationToken));
    }

    /// <summary>Runs the capture and its controls without saving anything.</summary>
    [HttpPost("preview")]
    public Task<ActionResult<FuelLoadResponse>> Preview(
        CaptureFuelLoadRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(service.PreviewAsync, request, cancellationToken);

    private async Task<ActionResult<FuelLoadResponse>> RunAsync(
        Func<CaptureFuelLoadRequest, Guid, CancellationToken, Task<Outcome<FuelLoadResponse>>> action,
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
            return ToActionResult(await action(request, companyId, cancellationToken));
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
            OutcomeStatus.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: "No se pudo guardar", detail: outcome.Message),
            _ => throw new InvalidOperationException("Unknown outcome."),
        };
}