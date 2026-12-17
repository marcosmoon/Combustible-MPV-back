using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

/// <summary>The ticket duplicate, amount and deadline controls: pure methods, every branch and boundary.</summary>
public class TicketControlsTests
{
    private const string Uuid = "3FA85F64-5717-4562-B3FC-2C963F66AFA6";
    private static readonly DateOnly LoadDay = new(2026, 12, 10);

    private static ControlInput WithTicket(decimal loadAmount = 868.36m, decimal? ticketAmount = 868.36m, decimal tolerance = 1m, int others = 0) =>
        new(null, null, Amount: loadAmount, TicketUuid: Uuid, TicketAmount: ticketAmount, TicketAmountTolerancePercent: tolerance, OtherTicketLoads: others);

    private static ControlInput WithoutTicket(DateOnly today, int days = 5) =>
        new(null, null, LoadDate: LoadDay, TicketDeadlineDays: days, Today: today);

    public static TheoryData<LoadControl> DuplicateAndAmount => new(LoadControl.TicketDuplicate, LoadControl.TicketAmount);

    [Theory]
    [MemberData(nameof(DuplicateAndAmount))]
    public void WithoutTicket_IsNotEvaluatedWithTheNoTicketReason(LoadControl control)
    {
        var outcome = FuelControls.Check(control, new ControlInput(null, null, Amount: 100m));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("La carga no tiene ticket.", outcome.Reason);
        Assert.Null(outcome.Severity);
    }

    [Fact]
    public void Duplicate_WithNoOtherLoadWithTheSameUuid_Passes()
    {
        var outcome = FuelControls.CheckTicketDuplicate(WithTicket(others: 0));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal(1m, Assert.Single(outcome.Values!).Value);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 4)]
    public void Duplicate_WithOtherLoadsWithTheSameUuid_IsACriticalAlertCountingEveryLoad(int others, int total)
    {
        var outcome = FuelControls.CheckTicketDuplicate(WithTicket(others: others));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Critical, outcome.Severity);
        var value = Assert.Single(outcome.Values!);
        Assert.Equal(("Cargas con el mismo UUID", (decimal)total, LoadCheckValueOrigin.Calculated), (value.Name, value.Value, value.Origin));
    }

    [Fact]
    public void Amount_WithAnEqualAmount_Passes()
    {
        var outcome = FuelControls.CheckTicketAmount(WithTicket());

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(0m, outcome.Values!.Single(v => v.Name == "Diferencia").Value);
    }

    [Fact]
    public void Amount_WorkedExample_880AlertsWith1Point34Percent()
    {
        var outcome = FuelControls.CheckTicketAmount(WithTicket(ticketAmount: 880m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Equal(1.34m, outcome.Values!.Single(v => v.Name == "Diferencia").Value);
        Assert.Equal(1m, outcome.Values!.Single(v => v.Name == "Tolerancia").Value);
        Assert.Equal(LoadCheckValueOrigin.ClientSettings, outcome.Values!.Single(v => v.Name == "Tolerancia").Origin);
        Assert.Equal(LoadCheckValueOrigin.Ticket, outcome.Values!.Single(v => v.Name == "Monto del ticket").Origin);
        Assert.Equal(LoadCheckValueOrigin.Capture, outcome.Values!.Single(v => v.Name == "Monto de la carga").Origin);
    }

    [Fact]
    public void Amount_WorkedExample_875PassesWith0Point76Percent()
    {
        var outcome = FuelControls.CheckTicketAmount(WithTicket(ticketAmount: 875m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(0.76m, outcome.Values!.Single(v => v.Name == "Diferencia").Value);
    }

    [Theory]
    [InlineData(101, true)]
    [InlineData(99, true)]
    [InlineData(101.01, false)]
    [InlineData(98.99, false)]
    public void Amount_ExactlyTheToleranceIsNotAnAlert(double ticket, bool passes)
    {
        // Load 100, tolerance 1 %: 101 and 99 are exactly 1 %, one cent more is over.
        var outcome = FuelControls.CheckTicketAmount(WithTicket(loadAmount: 100m, ticketAmount: (decimal)ticket));

        Assert.Equal(passes ? LoadCheckResult.Passed : LoadCheckResult.Alert, outcome.Result);
    }

    [Fact]
    public void Amount_WithZeroTolerance_AnyDifferenceAlerts()
    {
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckTicketAmount(WithTicket(loadAmount: 100m, ticketAmount: 100.01m, tolerance: 0m)).Result);
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckTicketAmount(WithTicket(loadAmount: 100m, ticketAmount: 100m, tolerance: 0m)).Result);
    }

    [Fact]
    public void Amount_WithoutTicketAmount_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckTicketAmount(WithTicket(ticketAmount: null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("El ticket no tiene monto.", outcome.Reason);
    }

    [Fact]
    public void Deadline_WithATicket_PassesEvenAfterTheDeadline()
    {
        var input = WithoutTicket(LoadDay.AddDays(60)) with { TicketUuid = Uuid };

        var outcome = FuelControls.CheckTicketDeadline(input);

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Reason);
    }

    [Theory]
    [InlineData(0, "Pendiente de comprobar. Vence el 15/12/2026.")]
    [InlineData(5, "Pendiente de comprobar. Vence el 15/12/2026.")]
    public void Deadline_WithoutTicketWithinTheDeadline_IsPendingAndTheDueDateIsInclusive(int daysAfterLoad, string reason)
    {
        var outcome = FuelControls.CheckTicketDeadline(WithoutTicket(LoadDay.AddDays(daysAfterLoad)));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(reason, outcome.Reason);
        Assert.Null(outcome.Severity);
        Assert.Null(outcome.Values);
    }

    [Fact]
    public void Deadline_WorkedExample_AlertsTheDayAfterTheDueDate()
    {
        var outcome = FuelControls.CheckTicketDeadline(WithoutTicket(new DateOnly(2026, 12, 16)));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Null(outcome.Reason);
        Assert.Equal("Venció el plazo de comprobación (5 días)", outcome.Formula);
        Assert.Equal(1m, outcome.Values!.Single(v => v.Name == "Días de atraso").Value);
        Assert.Equal(5m, outcome.Values!.Single(v => v.Name == "Plazo de comprobación").Value);
    }

    [Fact]
    public void Deadline_WithOneDayOfDeadline_AlertsTwoDaysAfterTheLoad()
    {
        Assert.Equal(LoadCheckResult.NotEvaluated, FuelControls.CheckTicketDeadline(WithoutTicket(LoadDay.AddDays(1), days: 1)).Result);
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckTicketDeadline(WithoutTicket(LoadDay.AddDays(2), days: 1)).Result);
    }

    [Fact]
    public void Deadline_WithoutTodayOrLoadDate_IsNotEvaluated()
    {
        Assert.Equal(LoadCheckResult.NotEvaluated, FuelControls.CheckTicketDeadline(new ControlInput(null, null, LoadDate: LoadDay)).Result);
        Assert.Equal(LoadCheckResult.NotEvaluated, FuelControls.CheckTicketDeadline(new ControlInput(null, null, Today: LoadDay)).Result);
    }

    [Fact]
    public void TheExplicitMethodsAgreeWithTheDispatcher()
    {
        var input = WithTicket(ticketAmount: 880m, others: 1);

        Assert.Equal(FuelControls.CheckTicketDuplicate(input).Result, FuelControls.Check(LoadControl.TicketDuplicate, input).Result);
        Assert.Equal(FuelControls.CheckTicketAmount(input).Values, FuelControls.Check(LoadControl.TicketAmount, input).Values);
        Assert.Equal(
            FuelControls.CheckTicketDeadline(WithoutTicket(LoadDay)).Reason,
            FuelControls.Check(LoadControl.TicketDeadline, WithoutTicket(LoadDay)).Reason);
    }
}