using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Csv;
using Combustible.Api.Common.Results;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.Dashboard.VehiclePerformance;

/// <summary>Lives in Dashboard (it reads loads, which Fleet cannot depend on) but extends the <c>api/vehicles</c> resource.</summary>
[ApiController]
[Route("api/vehicles/performance")]
[Authorize(Policy = Policies.CompanyScoped)]
public class VehiclePerformanceController(CurrentCompany currentCompany, VehiclePerformanceService service)
    : CompanyScopedControllerBase(currentCompany, "sus vehículos")
{
    [HttpGet]
    public async Task<ActionResult<VehiclePerformanceResponse>> Get(int days = 90, CancellationToken cancellationToken = default)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.GetAsync(days, companyId, cancellationToken);
        return outcome.Status == OutcomeStatus.Ok
            ? outcome.Value!
            : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
    }

    /// <summary>The same data as <c>GET /api/vehicles/performance</c> as a CSV file.</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(int days = 90, CancellationToken cancellationToken = default)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var outcome = await service.GetAsync(days, companyId, cancellationToken);
        if (outcome.Status != OutcomeStatus.Ok)
        {
            return ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        return CsvExport.ToFile(
            "rendimiento.csv",
            ["Placa", "Activo", "Rendimiento esperado (km/L)", "Origen del esperado", "Rendimiento real (km/L)", "Km recorridos", "Litros", "Cargas", "Desviación (%)", "Puntaje de alertas"],
            outcome.Value!.Items.Select(i => (IReadOnlyList<object?>)
            [
                i.Plate, i.Active, i.ExpectedKmPerLiter, i.ExpectedSource == Fleet.Vehicles.VehicleValueSource.Adjusted ? "Ajustado" : "Catálogo",
                i.ActualKmPerLiter, i.KmTravelled, i.LitersUsed, i.LoadsCount, i.DeviationPercent, i.Score,
            ]));
    }
}