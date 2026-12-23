using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Csv;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Dashboard.Summary;

[ApiController]
[Route("api/dashboard")]
[Authorize(Policy = Policies.CompanyScoped)]
public class DashboardController(CurrentCompany currentCompany, DashboardService service)
    : CompanyScopedControllerBase(currentCompany, "su panel")
{
    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get(int days = 30, CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.GetAsync(days, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok ? outcome.Value! : Invalid(outcome.Errors!);
    }

    /// <summary>The loads behind the estimated loss of the dashboard, as a CSV file.</summary>
    [HttpGet("loss/export")]
    public async Task<IActionResult> ExportLoss(int days = 30, CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.LossDetailAsync(days, cancellationToken);
        if (outcome.Status != OutcomeStatus.Ok)
        {
            return Invalid(outcome.Errors!);
        }

        return CsvExport.ToFile(
            "perdida.csv",
            ["Fecha", "Hora", "Placa", "Conductor", "Litros de exceso", "Importe de exceso", "Sobreprecio", "Total"],
            outcome.Value!.Select(l => (IReadOnlyList<object?>)
            [
                l.LoadDate, l.LoadTime, l.VehiclePlate, l.DriverName, l.ExcessLiters, l.ExcessLitersAmount, l.OverpriceAmount, l.Total,
            ]));
    }

    private ActionResult Invalid(IReadOnlyDictionary<string, string[]> errors) =>
        ValidationProblem(new ValidationProblemDetails(errors.ToDictionary(kv => kv.Key, kv => kv.Value))
        {
            Title = "Hay datos inválidos.",
            Status = StatusCodes.Status400BadRequest,
        });
}