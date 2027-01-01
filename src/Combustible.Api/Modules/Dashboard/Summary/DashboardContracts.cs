namespace Combustible.Api.Modules.Dashboard.Summary;

/// <summary>
/// Indicators of the last <c>days</c> days (today included, Mexico City time). Only authorized loads count toward spend,
/// liters, price and estimated loss; unauthorized loads are counted apart and each one is also one alert. <c>Daily</c> has one entry per day of the range.
/// </summary>
public record DashboardResponse(
    DateOnly From,
    DateOnly To,
    int LoadsCount,
    decimal TotalAmount,
    decimal TotalLiters,
    decimal AveragePricePerLiter,
    int UnauthorizedCount,
    int OpenAlertsCount,
    int OpenCriticalAlertsCount,
    int PendingTicketCount,
    decimal EstimatedLossExcessLiters,
    decimal EstimatedLossOverprice,
    decimal EstimatedLossTotal,
    int ReviewedAlertsCount,
    int ConfirmedAlertsCount,
    IReadOnlyList<DailySpend> Daily,
    IReadOnlyList<VehicleRisk> VehicleRisk);

/// <summary><c>HasOpenCriticalAlert</c> marks the days with an open critical alert (the red dot of the chart).</summary>
public record DailySpend(DateOnly Date, decimal Amount, decimal Liters, bool HasOpenCriticalAlert);

/// <summary>Score = 10 per open critical alert + 4 per open medium + 1 per open low; reviewed alerts do not count.</summary>
public record VehicleRisk(
    Guid VehicleId,
    string Plate,
    string? DriverName,
    int Score,
    int CriticalCount,
    int MediumCount,
    int LowCount,
    int LoadsCount);

/// <summary>A load that adds to the estimated loss, for the export.</summary>
public record LossDetail(
    DateOnly LoadDate,
    TimeOnly LoadTime,
    string? VehiclePlate,
    string? DriverName,
    decimal ExcessLiters,
    decimal ExcessLitersAmount,
    decimal OverpriceAmount,
    decimal Total);