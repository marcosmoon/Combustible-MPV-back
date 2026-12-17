using Combustible.Api.Modules.Fleet.Vehicles;

namespace Combustible.Api.Modules.Dashboard.VehiclePerformance;

/// <summary>
/// Real against expected yield of every vehicle of the company for the last <c>days</c> days. <c>ToleranceMarkPercent</c> is
/// the company's performance tolerance (the mark of the bar); items are sorted worst deviation first, vehicles without data last.
/// </summary>
public record VehiclePerformanceResponse(
    DateOnly From,
    DateOnly To,
    decimal ToleranceMarkPercent,
    IReadOnlyList<VehiclePerformanceItem> Items);

/// <summary>
/// <c>ActualKmPerLiter</c> = km between consecutive odometer readings of authorized loads in the period ÷ liters of the loads
/// that close each interval; <c>null</c> with fewer than two loads with odometer. <c>DeviationPercent</c> = (actual − expected)
/// ÷ expected × 100: negative means the vehicle yields less than expected; <c>null</c> when the actual yield is unknown.
/// <c>Score</c> is the weighted sum of the vehicle's open alerts in the period.
/// </summary>
public record VehiclePerformanceItem(
    Guid VehicleId,
    string Plate,
    bool Active,
    decimal ExpectedKmPerLiter,
    VehicleValueSource ExpectedSource,
    decimal? ActualKmPerLiter,
    decimal KmTravelled,
    decimal LitersUsed,
    int LoadsCount,
    decimal? DeviationPercent,
    int Score);