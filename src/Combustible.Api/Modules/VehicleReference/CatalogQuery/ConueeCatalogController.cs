using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.VehicleReference.CatalogQuery;

[ApiController]
[Authorize(Policy = Policies.Superadmin)]
[Route("api/conuee-catalog")]
public class ConueeCatalogController(AppDbContext db) : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet("versions")]
    public async Task<ActionResult<IReadOnlyList<CatalogVersionResponse>>> ListVersions(CancellationToken cancellationToken)
    {
        var versions = await db.Set<VehicleCatalogVersion>()
            .AsNoTracking()
            .OrderByDescending(v => v.Year).ThenByDescending(v => v.ImportedAt)
            .ToListAsync(cancellationToken);

        // Ordered by year then newest first, so the first version of each year is its latest.
        var latestIds = versions.GroupBy(v => v.Year).Select(g => g.First().Id).ToHashSet();
        return versions
            .Select(v => new CatalogVersionResponse(
                v.Id,
                v.Year,
                v.FileName,
                v.SourceUrl,
                v.ImportedAt,
                latestIds.Contains(v.Id),
                v.TotalRows,
                v.ImportedCount,
                v.NotApplicableCount,
                v.DiscardedCount))
            .ToList();
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<CatalogItemResponse>>> List(
        int? year,
        Guid? versionId,
        string? search,
        bool? applicable,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var versions = db.Set<VehicleCatalogVersion>().AsNoTracking();
        if (versionId is { } id)
        {
            if (!await versions.AnyAsync(v => v.Id == id, cancellationToken))
            {
                return Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Versión no encontrada",
                    detail: $"No existe la versión '{id}' del catálogo.");
            }

            versions = versions.Where(v => v.Id == id);
        }
        else
        {
            // Older versions of a year are history: only the newest version of each year is listed.
            versions = versions.Where(v => !db.Set<VehicleCatalogVersion>().Any(o => o.Year == v.Year && o.ImportedAt > v.ImportedAt));
        }

        if (year is { } y)
        {
            versions = versions.Where(v => v.Year == y);
        }

        var items = db.Set<VehicleReferenceData>()
            .AsNoTracking()
            .Join(versions, d => d.VehicleCatalogVersionId, v => v.Id, (d, v) => new { Data = d, Version = v });

        if (search?.Trim() is { Length: > 0 } term)
        {
            items = items.Where(x => x.Data.Brand.Contains(term) || x.Data.Model.Contains(term));
        }

        if (applicable is { } isApplicable)
        {
            items = items.Where(x => x.Data.IsApplicable == isApplicable);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await items.CountAsync(cancellationToken);
        var pageItems = await items
            .OrderBy(x => x.Data.Brand).ThenBy(x => x.Data.Model).ThenBy(x => x.Data.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var response = pageItems
            .Select(x => new CatalogItemResponse(
                x.Data.Id,
                x.Data.Brand,
                x.Data.Model,
                x.Data.Year,
                x.Data.FuelTypeText,
                x.Data.CombinedKmPerLiter,
                x.Data.IsApplicable,
                x.Data.NotApplicableReason,
                x.Version.Id,
                x.Version.FileName,
                x.Version.ImportedAt,
                x.Version.SourceUrl,
                x.Data.IsApplicable ? FuelCompatibility.AllowedFuelTypeIds(x.Data.FuelTypeText) : []))
            .ToList();
        return new PagedResponse<CatalogItemResponse>(response, page, pageSize, total);
    }
}