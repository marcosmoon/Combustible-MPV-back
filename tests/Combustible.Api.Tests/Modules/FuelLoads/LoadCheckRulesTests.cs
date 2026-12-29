using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

public class LoadCheckRulesTests
{
    private const LoadCheckResult Passed = LoadCheckResult.Passed;
    private const LoadCheckResult Alert = LoadCheckResult.Alert;
    private const LoadCheckResult NotEvaluated = LoadCheckResult.NotEvaluated;

    [Fact]
    public void Evaluation_WhenEveryControlPassed_IsPassed() =>
        Assert.Equal(Passed, LoadCheckRules.Evaluation([Passed, Passed, Passed]));

    [Fact]
    public void Evaluation_WhenAnyControlIsNotEvaluated_IsNeverPassed() =>
        Assert.Equal(NotEvaluated, LoadCheckRules.Evaluation([Passed, NotEvaluated, Passed]));

    [Fact]
    public void Evaluation_WhenEveryControlIsNotEvaluated_IsNotEvaluated() =>
        Assert.Equal(NotEvaluated, LoadCheckRules.Evaluation([NotEvaluated, NotEvaluated, NotEvaluated]));

    [Fact]
    public void Evaluation_WhenAnyControlAlerts_IsAlert() =>
        Assert.Equal(Alert, LoadCheckRules.Evaluation([Passed, Alert, Passed]));

    [Fact]
    public void Evaluation_AlertWinsOverNotEvaluated() =>
        Assert.Equal(Alert, LoadCheckRules.Evaluation([NotEvaluated, Alert, Passed]));

    [Fact]
    public void ToResponses_OrdersTheControlsInTheFixedOrder()
    {
        var checks = new[]
        {
            Check(LoadControl.Schedule),
            Check(LoadControl.AmountCap),
            Check(LoadControl.Gps),
            Check(LoadControl.OdometerPhoto),
            Check(LoadControl.Identity),
            Check(LoadControl.ExpectedConsumption),
            Check(LoadControl.Splitting),
            Check(LoadControl.TankCapacity),
            Check(LoadControl.ActualYield),
            Check(LoadControl.FuelPrice),
            Check(LoadControl.OdometerConsistency),
            Check(LoadControl.TicketDeadline),
            Check(LoadControl.TicketDuplicate),
            Check(LoadControl.TicketAmount),
        };

        var responses = LoadCheckRules.ToResponses(checks, new HashSet<Guid>());

        Assert.Equal(
            LoadCheckRules.Controls,
            responses.Select(r => r.Control));
    }

    private static LoadCheck Check(LoadControl control) => new()
    {
        Id = Guid.NewGuid(),
        Control = control,
        Result = NotEvaluated,
        Reason = "motivo",
    };
}