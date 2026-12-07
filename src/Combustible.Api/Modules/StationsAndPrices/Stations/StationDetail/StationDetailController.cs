using Combustible.Api.Data;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.StationDetail;

[ApiController]
[Route("api/fuel-stations/{id:guid}")]
public class StationDetailController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<FuelStationResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var station = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(FuelStationResponse.Projection)
            .FirstOrDefaultAsync(cancellationToken);
        return station is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Estación no encontrada", detail: $"No existe la estación '{id}'.")
            : station;
    }
}