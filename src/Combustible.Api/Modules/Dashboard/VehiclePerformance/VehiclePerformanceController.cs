using Combustible.Api.Common.Auth;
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
}