using Combustible.Api.Common.Auth;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Combustible.Api.Modules.FuelLoads.DriverHome;

[ApiController]
[Route("api/driver")]
[Authorize(Policy = Policies.Driver)]
public class DriverHomeController(CurrentCompany currentCompany, DriverHomeService service)
    : CompanyScopedControllerBase(currentCompany, "sus datos")
{
    [HttpGet("home")]
    public async Task<ActionResult<DriverHomeResponse>> Home(CancellationToken cancellationToken)
    {
        var (companyId, problem) = await ResolveCompanyAsync(cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return await service.GetAsync(companyId, User.FindFirst("sub")!.Value, cancellationToken);
    }
}