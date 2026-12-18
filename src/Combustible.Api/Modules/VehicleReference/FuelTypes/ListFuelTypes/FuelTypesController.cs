using Combustible.Api.Common.Auth;
using Combustible.Api.Data;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.VehicleReference.FuelTypes.ListFuelTypes;

[ApiController]
[Authorize(Policy = Policies.CompanyScoped)]
[Route("api/fuel-types")]
public class FuelTypesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FuelTypeResponse>>> List(CancellationToken cancellationToken) =>
        await db.Set<FuelType>()
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .Select(f => new FuelTypeResponse(f.Id, f.Name, f.CneCode))
            .ToListAsync(cancellationToken);
}

public record FuelTypeResponse(Guid Id, string Name, string CneCode);