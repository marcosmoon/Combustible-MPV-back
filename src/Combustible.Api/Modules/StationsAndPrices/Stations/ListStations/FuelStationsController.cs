using Combustible.Api.Common.Paging;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.ListStations;

[ApiController]
[Route("api/fuel-stations")]
public class FuelStationsController(AppDbContext db) : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<FuelStationResponse>>> List(
        string? search,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var stations = db.Set<FuelStation>().AsNoTracking();
        if (search?.Trim() is { Length: > 0 } term)
        {
            stations = stations.Where(s => s.Name.Contains(term) || s.CreId!.Contains(term) || s.PlaceId == term);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await stations.CountAsync(cancellationToken);
        var items = await stations
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(FuelStationResponse.Projection)
            .ToListAsync(cancellationToken);
        return new PagedResponse<FuelStationResponse>(items, page, pageSize, total);
    }
}