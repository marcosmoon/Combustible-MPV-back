using Combustible.Api.Common.Time;
using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices;

/// <summary>
/// Recalculates the reference price of every zone and fuel after a CNE import. The median is
/// computed by SQL Server (<c>PERCENTILE_CONT(0.5)</c>) with the latest CNE price of each station,
/// so stations without a zone and prices not published by CNE do not count. The set-based work
/// lives in the <c>dbo.usp_RecalculateReferencePrices</c> stored procedure.
/// </summary>
public class ReferencePriceCalculator(AppDbContext db)
{
    /// <summary>Recalculates the reference prices of the Mexico City date of <paramref name="importedAt"/>.</summary>
    public async Task RecalculateAsync(DateTimeOffset importedAt, CancellationToken cancellationToken)
    {
        var cutoff = DateOnly.FromDateTime(MexicoTime.ToLocal(importedAt));
        var before = MexicoTime.EndOfDay(cutoff);
        var origin = nameof(ReferencePriceOrigin.CneCalculated);

        await db.Database.ExecuteSqlAsync(
            $"""
            EXEC dbo.usp_RecalculateReferencePrices
                @CutoffDate = {cutoff},
                @Before = {before},
                @Origin = {origin}
            """,
            cancellationToken);
    }
}