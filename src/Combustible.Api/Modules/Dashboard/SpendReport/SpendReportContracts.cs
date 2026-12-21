namespace Combustible.Api.Modules.Dashboard.SpendReport;

/// <summary>
/// Spend and liters of the authorized loads of the last <c>days</c> days grouped by <c>GroupBy</c> (<c>vehicle</c> or <c>driver</c>).
/// Items are sorted by risk score first, then by amount. Loads without vehicle or driver go to the "Sin asignar" item
/// (<c>Id</c> null) so the totals always add up.
/// </summary>
public record SpendReportResponse(
    DateOnly From,
    DateOnly To,
    string GroupBy,
    SpendReportTotals Totals,
    IReadOnlyList<SpendReportItem> Items);

public record SpendReportTotals(decimal Amount, decimal Liters, int LoadsCount);

/// <summary>
/// <c>AveragePricePerLiter</c> = amount ÷ liters (3 decimals, <c>null</c> without liters). <c>Score</c> and the counts are the
/// open alerts of the loads of the group in the period (10 per critical, 4 per medium, 1 per low).
/// </summary>
public record SpendReportItem(
    Guid? Id,
    string Name,
    decimal Amount,
    decimal Liters,
    int LoadsCount,
    decimal? AveragePricePerLiter,
    int Score,
    int CriticalCount,
    int MediumCount,
    int LowCount);