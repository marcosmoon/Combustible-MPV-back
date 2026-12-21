using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Csv;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Dashboard.SpendReport;

[ApiController]
[Route("api/reports/spend")]
[Authorize(Policy = Policies.CompanyScoped)]
public class SpendReportController(CurrentCompany currentCompany, SpendReportService service)
    : CompanyScopedControllerBase(currentCompany, "sus cargas")
{
    [HttpGet]
    public async Task<ActionResult<SpendReportResponse>> Get(int days = 30, string groupBy = SpendReportService.ByVehicle, CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.GetAsync(days, groupBy, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok ? outcome.Value! : Invalid(outcome);
    }

    /// <summary>The same data as <c>GET /api/reports/spend</c> as a CSV file.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(int days = 30, string groupBy = SpendReportService.ByVehicle, CancellationToken cancellationToken = default)
    {
        var (_, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.GetAsync(days, groupBy, cancellationToken);
        if (outcome.Status != OutcomeStatus.Ok)
        {
            return Invalid(outcome);
        }

        var report = outcome.Value!;
        return CsvExport.ToFile(
            "gasto.csv",
            [report.GroupBy == SpendReportService.ByDriver ? "Conductor" : "Vehículo", "Gasto", "Litros", "Cargas", "Precio promedio por litro", "Puntaje de alertas", "Críticas", "Medias", "Bajas"],
            report.Items.Select(i => (IReadOnlyList<object?>)
            [
                i.Name, i.Amount, i.Liters, i.LoadsCount, i.AveragePricePerLiter, i.Score, i.CriticalCount, i.MediumCount, i.LowCount,
            ]));
    }

    private ActionResult Invalid(Outcome<SpendReportResponse> outcome) =>
        ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
        {
            Title = "Hay datos inválidos.",
            Status = StatusCodes.Status400BadRequest,
        });
}