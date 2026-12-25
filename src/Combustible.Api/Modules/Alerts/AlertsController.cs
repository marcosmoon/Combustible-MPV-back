using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Csv;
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

    /// <summary>The same list as <c>GET /api/alerts</c> with the same filters, as a CSV file (up to 10,000 rows).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(
        AlertReviewStatus? status,
        LoadCheckSeverity? severity,
        Guid? vehicleId,
        DateOnly? from,
        DateOnly? to,
        CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var check = await service.ListAsync(status, severity, vehicleId, from, to, 1, 1, cancellationToken);
        if (check.Status != OutcomeStatus.Ok)
        {
            return ToActionResult(check).Result!;
        }

        var alerts = await CsvExport.AllPagesAsync(async (page, size) =>
            (await service.ListAsync(status, severity, vehicleId, from, to, page, size, cancellationToken)).Value!);
        return CsvExport.ToFile(
            "alertas.csv",
            ["Fecha", "Hora", "Placa", "Conductor", "Control", "Severidad", "Informativa", "Regla", "Estado", "Motivo de la revisión", "Comentario", "Revisó", "Fecha de revisión"],
            alerts.Select(a => (IReadOnlyList<object?>)
            [
                a.LoadDate, a.LoadTime, a.VehiclePlate, a.DriverName, a.Unauthorized ? $"Carga no autorizada: {string.Join(", ", a.Reasons.Select(ExportLabels.Control))}" : ExportLabels.Control(a.Control), ExportLabels.Severity(a.Severity), a.Informative,
                a.Formula, ExportLabels.ReviewStatus(a.Status), ExportLabels.ReviewReason(a.ReviewReason), a.ReviewNote, a.ReviewedBy, a.ReviewedAt,
            ]));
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