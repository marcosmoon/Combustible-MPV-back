using Combustible.Api.Data;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

/// <summary>Evaluation parameters of an activated client, read by other modules.</summary>
public sealed record CompanySettings(
    decimal PerformanceTolerancePercent,
    decimal PriceTolerancePercent,
    decimal DefaultKmPerDay,
    decimal SplittingWindowHours,
    int RestrictedHoursStart,
    int RestrictedHoursEnd,
    decimal CapMarginPercent,
    decimal DefaultDistanceKm,
    int TicketDeadlineDays,
    decimal TicketAmountTolerancePercent,
    ControlMode IdentityMode,
    ControlMode AmountCapMode,
    ControlMode GpsMode,
    ControlMode OdometerPhotoMode,
    bool AllowTollRoads,
    decimal? FixedPricePerLiter,
    decimal DeviationMarginPercent);

/// <summary>Public read of the client parameters used by Fleet and FuelLoads.</summary>
public class CompanySettingsService(AppDbContext db)
{
    /// <summary>Settings of an activated client; activation always creates them.</summary>
    public async Task<CompanySettings> GetAsync(Guid companyId, CancellationToken cancellationToken) =>
        await db.Set<ClientSettings>()
            .AsNoTracking()
            .Where(settings => settings.CompanyId == companyId)
            .Select(settings => new CompanySettings(
                settings.PerformanceTolerancePercent,
                settings.PriceTolerancePercent,
                settings.DefaultKmPerDay,
                settings.SplittingWindowHours,
                settings.RestrictedHoursStart,
                settings.RestrictedHoursEnd,
                settings.CapMarginPercent,
                settings.DefaultDistanceKm,
                settings.TicketDeadlineDays,
                settings.TicketAmountTolerancePercent,
                settings.IdentityMode,
                settings.AmountCapMode,
                settings.GpsMode,
                settings.OdometerPhotoMode,
                settings.AllowTollRoads,
                settings.FixedPricePerLiter,
                settings.DeviationMarginPercent))
            .SingleAsync(cancellationToken);
}