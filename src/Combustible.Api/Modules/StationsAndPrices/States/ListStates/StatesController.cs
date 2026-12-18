using Combustible.Api.Common.Auth;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.States.ListStates;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/states")]
public class StatesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StateResponse>>> List(CancellationToken cancellationToken)
    {
        var states = await db.States
            .AsNoTracking()
            .OrderBy(s => s.CveEnt)
            .Select(s => new StateResponse(s.Id, s.CveEnt, s.Name))
            .ToListAsync(cancellationToken);

        return states;
    }
}