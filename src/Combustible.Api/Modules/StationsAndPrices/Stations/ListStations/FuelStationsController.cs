using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.Stations.RegisterStation;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.Stations.ListStations;

[ApiController]
[Authorize(Policy = Policies.CompanyScoped)]
[Route("api/fuel-stations")]
public class FuelStationsController(AppDbContext db, ManualStationService manualStations) : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<FuelStationResponse>>> List(
        string? search,
        bool withoutZone = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var stations = db.Set<FuelStation>().AsNoTracking();
        if (search?.Trim() is { Length: > 0 } term)
        {
            stations = stations.Where(s => s.Name.Contains(term) || s.CreId!.Contains(term) || s.PlaceId == term);
        }

        if (withoutZone)
        {
            stations = stations.Where(s => s.StateId == null);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await stations.CountAsync(cancellationToken);
        var items = await stations
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToResponse(db)
            .ToListAsync(cancellationToken);
        return new PagedResponse<FuelStationResponse>(items, page, pageSize, total);
    }

    [Authorize(Policy = Policies.Superadmin)]
    [HttpPost]
    public async Task<ActionResult<FuelStationResponse>> CreateManual(
        ManualStationRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await manualStations.CreateAsync(request, cancellationToken);
        if (outcome.Errors is { } errors)
        {
            return ValidationProblem(new ValidationProblemDetails(errors.ToDictionary(kv => kv.Key, kv => kv.Value))
            {
                Title = "Hay datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        var station = outcome.Station!;
        return Created($"/api/fuel-stations/{station.Id}", station);
    }
}