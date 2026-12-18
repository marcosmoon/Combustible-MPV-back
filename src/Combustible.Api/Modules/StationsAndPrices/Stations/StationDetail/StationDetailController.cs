using Combustible.Api.Common.Auth;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.StationDetail;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/fuel-stations/{id:guid}")]
public class StationDetailController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<FuelStationResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var station = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == id)
            .ToResponse(db)
            .FirstOrDefaultAsync(cancellationToken);
        return station is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Estación no encontrada", detail: $"No existe la estación '{id}'.")
            : station;
    }
}