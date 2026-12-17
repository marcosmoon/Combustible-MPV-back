using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.Alerts;

public class AlertScoringTests
{
    private static readonly Guid Vehicle = Guid.NewGuid();

    [Fact]
    public void Score_WeighsCriticalTenMediumFourAndLowOne()
    {
        Assert.Equal(14, AlertScoring.Score(1, 1, 0));
        Assert.Equal(10, AlertScoring.Score(1, 0, 0));
        Assert.Equal(4, AlertScoring.Score(0, 1, 0));
        Assert.Equal(1, AlertScoring.Score(0, 0, 1));
        Assert.Equal(0, AlertScoring.Score(0, 0, 0));
        Assert.Equal(2 * 10 + 3 * 4 + 5, AlertScoring.Score(2, 3, 5));
    }

    [Fact]
    public void CountsOf_OnlyCountsOpenAlertsOfTheVehicle()
    {
        var today = new DateOnly(2026, 12, 17);
        AlertGroup[] groups =
        [
            new(Vehicle, today, LoadCheckSeverity.Critical, AlertReviewStatus.Open, 2),
            new(Vehicle, today.AddDays(-1), LoadCheckSeverity.Critical, AlertReviewStatus.Open, 1),
            new(Vehicle, today, LoadCheckSeverity.Medium, AlertReviewStatus.Open, 1),
            new(Vehicle, today, LoadCheckSeverity.Low, AlertReviewStatus.Reviewed, 4),
            new(Guid.NewGuid(), today, LoadCheckSeverity.Critical, AlertReviewStatus.Open, 9),
            new(null, today, LoadCheckSeverity.Critical, AlertReviewStatus.Open, 9),
        ];

        var counts = AlertScoring.CountsOf(groups, Vehicle);

        Assert.Equal((3, 1, 0), (counts.Critical, counts.Medium, counts.Low));
        Assert.Equal(34, counts.Score);
    }

    [Fact]
    public void CountsOf_WithoutAlerts_IsZero()
    {
        Assert.Equal(0, AlertScoring.CountsOf([], Vehicle).Score);
    }
}