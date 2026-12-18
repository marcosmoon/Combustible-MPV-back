using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.PriceHistory;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/fuel-stations/{stationId:guid}/prices")]
public class PriceHistoryController(AppDbContext db) : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<FuelPriceResponse>>> List(
        Guid stationId,
        Guid? fuelTypeId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!await StationExistsAsync(stationId, cancellationToken))
        {
            return StationNotFound(stationId);
        }

        var prices = db.Set<FuelPrice>().AsNoTracking().Where(p => p.FuelStationId == stationId);
        if (fuelTypeId is { } fuel)
        {
            prices = prices.Where(p => p.FuelTypeId == fuel);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await prices.CountAsync(cancellationToken);
        var items = await prices
            .Join(db.Set<FuelType>(), p => p.FuelTypeId, f => f.Id, (p, f) => new { Price = p, Fuel = f })
            .OrderByDescending(x => x.Price.EffectiveAt).ThenBy(x => x.Fuel.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new FuelPriceResponse(x.Price.Id, x.Fuel.Id, x.Fuel.Name, x.Price.Price, x.Price.EffectiveAt))
            .ToListAsync(cancellationToken);
        return new PagedResponse<FuelPriceResponse>(items, page, pageSize, total);
    }

    [HttpGet("at")]
    public async Task<ActionResult<IReadOnlyList<FuelPriceAtDateResponse>>> At(
        Guid stationId,
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        if (date is not { } day)
        {
            ModelState.AddModelError(nameof(date), "Indica la fecha (yyyy-MM-dd).");
            return ValidationProblem(ModelState);
        }

        if (!await StationExistsAsync(stationId, cancellationToken))
        {
            return StationNotFound(stationId);
        }

        var before = MexicoTime.EndOfDay(day);
        var rows = await db.Set<FuelType>()
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .Select(f => new
            {
                f.Id,
                f.Name,
                Current = db.Set<FuelPrice>()
                    .Where(p => p.FuelStationId == stationId && p.FuelTypeId == f.Id && p.EffectiveAt < before)
                    .OrderByDescending(p => p.EffectiveAt)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows
            .Select(r => new FuelPriceAtDateResponse(r.Id, r.Name, r.Current?.Price, r.Current?.EffectiveAt))
            .ToList();
    }

    private Task<bool> StationExistsAsync(Guid stationId, CancellationToken cancellationToken) =>
        db.Set<FuelStation>().AnyAsync(s => s.Id == stationId, cancellationToken);

    private ObjectResult StationNotFound(Guid id) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Estación no encontrada", detail: $"No existe la estación '{id}'.");
}