using Combustible.Api.Common.Auth;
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
        return outcome.Status == OutcomeStatus.Ok
            ? outcome.Value!
            : ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
    }
}