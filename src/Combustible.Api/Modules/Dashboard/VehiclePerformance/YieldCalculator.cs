namespace Combustible.Api.Modules.Dashboard.VehiclePerformance;

/// <summary>An authorized load with odometer, in the order it happened.</summary>
public record OdometerReading(int Odometer, decimal Liters);

public record YieldResult(decimal KmTravelled, decimal LitersUsed)
{
    /// <summary>Km per liter, or <c>null</c> when no interval was measured.</summary>
    public decimal? KmPerLiter => KmTravelled > 0 && LitersUsed > 0
        ? Math.Round(KmTravelled / LitersUsed, 2, MidpointRounding.AwayFromZero)
        : null;
}

public static class YieldCalculator
{
    /// <summary>
    /// Km are the differences between consecutive odometer readings and liters those of the load that closes each interval
    /// (the liters of the first load went to a trip before the period). An interval whose odometer does not go up is
    /// inconsistent data and is skipped, so it neither adds km nor liters.
    /// </summary>
    public static YieldResult Compute(IReadOnlyList<OdometerReading> readings)
    {
        decimal km = 0;
        decimal liters = 0;
        for (var i = 1; i < readings.Count; i++)
        {
            var travelled = readings[i].Odometer - readings[i - 1].Odometer;
            if (travelled <= 0)
            {
                continue;
            }

            km += travelled;
            liters += readings[i].Liters;
        }

        return new YieldResult(km, liters);
    }

    /// <summary>(actual − expected) ÷ expected × 100, 2 decimals; <c>null</c> without an actual or an expected yield.</summary>
    public static decimal? DeviationPercent(decimal? actual, decimal expected) =>
        actual is { } value && expected > 0
            ? Math.Round((value - expected) / expected * 100m, 2, MidpointRounding.AwayFromZero)
            : null;
}