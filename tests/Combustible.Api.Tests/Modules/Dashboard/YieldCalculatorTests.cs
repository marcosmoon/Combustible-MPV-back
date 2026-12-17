using Combustible.Api.Modules.Dashboard.VehiclePerformance;

namespace Combustible.Api.Tests.Modules.Dashboard;

public class YieldCalculatorTests
{
    [Fact]
    public void Compute_SumsTheKmBetweenReadingsAndTheLitersOfTheClosingLoads()
    {
        var result = YieldCalculator.Compute([new(1_000, 30m), new(1_300, 20m), new(1_700, 30m)]);

        Assert.Equal((700m, 50m, 14m), (result.KmTravelled, result.LitersUsed, result.KmPerLiter));
    }

    [Fact]
    public void Compute_WithFewerThanTwoReadings_HasNoYield()
    {
        Assert.Null(YieldCalculator.Compute([]).KmPerLiter);
        Assert.Null(YieldCalculator.Compute([new(1_000, 30m)]).KmPerLiter);
    }

    [Fact]
    public void Compute_SkipsIntervalsWhereTheOdometerDoesNotGoUp()
    {
        var result = YieldCalculator.Compute([new(1_000, 20m), new(1_000, 99m), new(900, 99m), new(1_300, 20m)]);

        Assert.Equal((400m, 20m, 20m), (result.KmTravelled, result.LitersUsed, result.KmPerLiter));
    }

    [Fact]
    public void KmPerLiter_RoundsToTwoDecimals()
    {
        Assert.Equal(3.33m, YieldCalculator.Compute([new(0, 1m), new(100, 30m)]).KmPerLiter);
    }

    [Theory]
    [InlineData(14, 15, -6.67)]
    [InlineData(16.5, 15, 10)]
    [InlineData(15, 15, 0)]
    public void DeviationPercent_IsActualMinusExpectedOverExpected(double actual, double expected, double deviation)
    {
        Assert.Equal(Math.Round((decimal)deviation, 2), YieldCalculator.DeviationPercent((decimal)actual, (decimal)expected));
    }

    [Fact]
    public void DeviationPercent_WithoutActualOrExpected_IsNull()
    {
        Assert.Null(YieldCalculator.DeviationPercent(null, 15m));
        Assert.Null(YieldCalculator.DeviationPercent(14m, 0m));
    }
}