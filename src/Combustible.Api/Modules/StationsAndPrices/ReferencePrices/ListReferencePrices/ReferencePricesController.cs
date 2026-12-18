using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices.ListReferencePrices;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/reference-prices")]
public class ReferencePricesController(AppDbContext db) : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<ReferencePriceResponse>>> List(
        Guid? stateId,
        Guid? fuelTypeId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var prices = db.ReferencePrices.AsNoTracking();
        if (stateId is { } state)
        {
            prices = prices.Where(p => p.StateId == state);
        }

        if (fuelTypeId is { } fuel)
        {
            prices = prices.Where(p => p.FuelTypeId == fuel);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await prices.CountAsync(cancellationToken);
        var items = await prices
            .Join(db.States, p => p.StateId, s => s.Id, (p, s) => new { Price = p, State = s })
            .Join(db.FuelTypes, x => x.Price.FuelTypeId, f => f.Id, (x, f) => new { x.Price, x.State, Fuel = f })
            .OrderByDescending(x => x.Price.CutoffDate)
            .ThenBy(x => x.State.CveEnt)
            .ThenBy(x => x.Fuel.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new ReferencePriceResponse(
                x.Price.Id,
                x.State.Id,
                x.State.Name,
                x.Fuel.Id,
                x.Fuel.Name,
                x.Price.CutoffDate,
                x.Price.Price,
                x.Price.Origin,
                x.Price.StationCount))
            .ToListAsync(cancellationToken);
        return new PagedResponse<ReferencePriceResponse>(items, page, pageSize, total);
    }
}