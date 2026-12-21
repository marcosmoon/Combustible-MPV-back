using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.Alerts;

public class LoadCheckReviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static readonly ControlOutcome StillAlert = new(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null, "otra fórmula");

    private static LoadCheck ReviewedAlert()
    {
        var check = new LoadCheck { Id = Guid.NewGuid(), Control = LoadControl.TankCapacity };
        check.Apply(new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, "fórmula"));
        check.MarkReviewed(AlertReviewReason.Justified, "Justificada", "ana", Now);
        return check;
    }

    [Fact]
    public void NewCheck_IsOpen()
    {
        var check = new LoadCheck();

        Assert.Equal(AlertReviewStatus.Open, check.ReviewStatus);
        Assert.Null(check.ReviewNote);
    }

    [Fact]
    public void MarkReviewed_StoresTheNoteTheReviewerAndTheTime()
    {
        var check = ReviewedAlert();

        Assert.Equal((AlertReviewStatus.Reviewed, "Justificada", "ana", (DateTimeOffset?)Now), (check.ReviewStatus, check.ReviewNote, check.ReviewedBy, check.ReviewedAt));
    }

    [Fact]
    public void Reopen_ClearsTheReviewButKeepsTheResult()
    {
        var check = ReviewedAlert();

        check.Reopen();

        Assert.Equal((AlertReviewStatus.Open, (string?)null, (string?)null, (DateTimeOffset?)null), (check.ReviewStatus, check.ReviewNote, check.ReviewedBy, check.ReviewedAt));
        Assert.Equal(LoadCheckResult.Alert, check.Result);
    }

    [Fact]
    public void Apply_KeepsTheReviewWhileTheCheckStaysAnAlert()
    {
        var check = ReviewedAlert();

        check.Apply(StillAlert);

        Assert.Equal((LoadCheckSeverity.Critical, "otra fórmula"), (check.Severity, check.Formula));
        Assert.Equal((AlertReviewStatus.Reviewed, "Justificada"), (check.ReviewStatus, check.ReviewNote));
    }

    [Theory]
    [InlineData(LoadCheckResult.Passed)]
    [InlineData(LoadCheckResult.NotEvaluated)]
    public void Apply_ClearsTheReviewWhenTheCheckStopsBeingAnAlert(LoadCheckResult result)
    {
        var check = ReviewedAlert();

        check.Apply(new ControlOutcome(result, null, result == LoadCheckResult.NotEvaluated ? "Sin datos." : null));

        Assert.Equal((AlertReviewStatus.Open, (string?)null, (string?)null, (DateTimeOffset?)null), (check.ReviewStatus, check.ReviewNote, check.ReviewedBy, check.ReviewedAt));
    }
}