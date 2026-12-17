using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

/// <summary>The odometer, real yield, splitting and schedule controls: pure methods, every branch and boundary.</summary>
public class SequenceControlsTests
{
    private static readonly DateOnly Day = new(2026, 12, 10);

    private static ControlInput Base => new(null, Guid.NewGuid(), LoadDate: Day, LoadTime: new TimeOnly(12, 0));

    private static ControlInput Odometer(int? odometer, int? previous) => Base with { Odometer = odometer, PreviousOdometer = previous };

    private static ControlInput Yield(int km, decimal liters, decimal kmPerLiter = 11.5m, decimal tolerance = 20m) => Base with
    {
        Odometer = 10_000 + km,
        PreviousOdometer = 10_000,
        Liters = liters,
        KmPerLiter = kmPerLiter,
        KmPerLiterOrigin = LoadCheckValueOrigin.Adjusted,
        PerformanceTolerancePercent = tolerance,
    };

    private static ControlInput Splitting(decimal windowHours, int minutesApart, int dayOffset = 0) => Base with
    {
        SplittingWindowHours = windowHours,
        OtherLoadDate = Day.AddDays(dayOffset),
        OtherLoadTime = new TimeOnly(12, 0).AddMinutes(minutesApart),
    };

    private static ControlInput Schedule(string time, int start = 22, int end = 6) => Base with
    {
        LoadTime = TimeOnly.Parse(time),
        RestrictedHoursStart = start,
        RestrictedHoursEnd = end,
    };

    public static TheoryData<LoadControl> NewControls => new(
        LoadControl.OdometerConsistency, LoadControl.ActualYield, LoadControl.Splitting, LoadControl.Schedule);

    [Theory]
    [MemberData(nameof(NewControls))]
    public void WithoutVehicle_IsNotEvaluatedWithTheLoadVehicleReason(LoadControl control)
    {
        var outcome = FuelControls.Check(control, new ControlInput(Guid.NewGuid(), null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("La carga no tiene vehículo.", outcome.Reason);
        Assert.Null(outcome.Severity);
    }

    [Fact]
    public void Odometer_GoingUp_Passes()
    {
        var outcome = FuelControls.CheckOdometerConsistency(Odometer(10_450, 10_000));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal(FuelControls.OdometerFormula, outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Odómetro", 10_450m, "km", LoadCheckValueOrigin.Capture),
                new LoadCheckValue("Odómetro anterior", 10_000m, "km", LoadCheckValueOrigin.PreviousLoad),
                new LoadCheckValue("Recorrido", 450m, "km", LoadCheckValueOrigin.Calculated),
            ],
            outcome.Values);
    }

    [Theory]
    [InlineData(10_001, 10_000, LoadCheckResult.Passed)]
    [InlineData(10_000, 10_000, LoadCheckResult.Alert)]
    [InlineData(9_990, 10_000, LoadCheckResult.Alert)]
    public void Odometer_Boundary_ZeroOrNegativeKmIsACriticalAlert(int odometer, int previous, LoadCheckResult expected)
    {
        var outcome = FuelControls.CheckOdometerConsistency(Odometer(odometer, previous));

        Assert.Equal(expected, outcome.Result);
        Assert.Equal(expected == LoadCheckResult.Alert ? LoadCheckSeverity.Critical : null, outcome.Severity);
        Assert.Null(outcome.Reason);
    }

    [Fact]
    public void Odometer_WithoutOdometerOnTheLoad_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckOdometerConsistency(Odometer(null, 10_000));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoOdometerReason, outcome.Reason);
    }

    [Fact]
    public void Odometer_FirstLoadWithOdometer_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckOdometerConsistency(Odometer(10_000, null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("Es la primera carga del vehículo con odómetro.", outcome.Reason);
    }

    [Fact]
    public void Yield_BelowTheMinimum_IsAMediumAlert()
    {
        var outcome = FuelControls.CheckActualYield(Yield(400, 50m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Equal(FuelControls.ActualYieldFormula, outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("km/L reales", 8m, "km/L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("km/L esperados", 11.5m, "km/L", LoadCheckValueOrigin.Adjusted),
                new LoadCheckValue("Tolerancia de rendimiento", 20m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Mínimo aceptado", 9.2m, "km/L", LoadCheckValueOrigin.Calculated),
            ],
            outcome.Values);
    }

    [Fact]
    public void Yield_AtTheExpectedYield_Passes()
    {
        var outcome = FuelControls.CheckActualYield(Yield(460, 40m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal(11.5m, outcome.Values![0].Value);
    }

    [Fact]
    public void Yield_EqualToTheMinimum_Passes()
    {
        // 368 km / 40 L = 9.2 km/L, exactly yield 11.5 x (1 - 20 %).
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckActualYield(Yield(368, 40m)).Result);
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckActualYield(Yield(367, 40m)).Result);
    }

    [Theory]
    [InlineData(0, 10_000)]
    [InlineData(9_000, 10_000)]
    public void Yield_WithIncoherentOdometer_IsNotEvaluated(int odometer, int previous)
    {
        var outcome = FuelControls.CheckActualYield(Yield(100, 10m) with { Odometer = odometer, PreviousOdometer = previous });

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("No se puede calcular sin odómetro coherente.", outcome.Reason);
    }

    [Fact]
    public void Yield_WithoutPreviousOdometerOrOdometer_IsNotEvaluated()
    {
        Assert.Equal(
            FuelControls.NoCoherentOdometerReason,
            FuelControls.CheckActualYield(Yield(100, 10m) with { PreviousOdometer = null }).Reason);
        Assert.Equal(
            FuelControls.NoCoherentOdometerReason,
            FuelControls.CheckActualYield(Yield(100, 10m) with { Odometer = null }).Reason);
    }

    [Fact]
    public void Yield_WithoutVehicleYield_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckActualYield(Yield(100, 10m) with { KmPerLiter = null, KmPerLiterOrigin = null });

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoYieldReason, outcome.Reason);
    }

    [Fact]
    public void Splitting_52MinutesApartInsideTwoHours_IsAMediumAlertWithTheDifference()
    {
        var outcome = FuelControls.CheckSplitting(Splitting(2m, -52));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Equal(FuelControls.SplittingFormula, outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Ventana de fraccionamiento", 2m, "h", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Diferencia con otra carga", 52m, "min", LoadCheckValueOrigin.OtherLoad),
            ],
            outcome.Values);
    }

    [Theory]
    [InlineData(120, LoadCheckResult.Alert)]
    [InlineData(-120, LoadCheckResult.Alert)]
    [InlineData(121, LoadCheckResult.Passed)]
    [InlineData(-121, LoadCheckResult.Passed)]
    [InlineData(180, LoadCheckResult.Passed)]
    [InlineData(0, LoadCheckResult.Alert)]
    public void Splitting_Boundary_ExactlyTheWindowIsAnAlert(int minutesApart, LoadCheckResult expected) =>
        Assert.Equal(expected, FuelControls.CheckSplitting(Splitting(2m, minutesApart)).Result);

    [Fact]
    public void Splitting_ThreeHoursApart_PassesKeepingTheWindowAsValue()
    {
        var outcome = FuelControls.CheckSplitting(Splitting(2m, 180));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal(
            [new LoadCheckValue("Ventana de fraccionamiento", 2m, "h", LoadCheckValueOrigin.ClientSettings)],
            outcome.Values);
    }

    [Fact]
    public void Splitting_WithoutAnotherLoad_Passes() =>
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckSplitting(Base with { SplittingWindowHours = 2m }).Result);

    [Fact]
    public void Splitting_CountsAcrossMidnightAndUsesFractionalWindows()
    {
        var acrossMidnight = Base with
        {
            LoadTime = new TimeOnly(23, 30),
            SplittingWindowHours = 1m,
            OtherLoadDate = Day.AddDays(1),
            OtherLoadTime = new TimeOnly(0, 15),
        };

        Assert.Equal(45m, FuelControls.CheckSplitting(acrossMidnight).Values![1].Value);
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckSplitting(acrossMidnight).Result);
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckSplitting(acrossMidnight with { SplittingWindowHours = 0.5m }).Result);
    }

    [Theory]
    [InlineData("23:40", LoadCheckResult.Alert)]
    [InlineData("12:00", LoadCheckResult.Passed)]
    [InlineData("22:00", LoadCheckResult.Alert)]
    [InlineData("21:59", LoadCheckResult.Passed)]
    [InlineData("05:59", LoadCheckResult.Alert)]
    [InlineData("06:00", LoadCheckResult.Passed)]
    [InlineData("00:00", LoadCheckResult.Alert)]
    public void Schedule_CrossingMidnight_UsesStartInclusiveEndExclusive(string time, LoadCheckResult expected)
    {
        var outcome = FuelControls.CheckSchedule(Schedule(time));

        Assert.Equal(expected, outcome.Result);
        Assert.Equal(expected == LoadCheckResult.Alert ? LoadCheckSeverity.Low : null, outcome.Severity);
        Assert.Equal(FuelControls.ScheduleFormula, outcome.Formula);
    }

    [Theory]
    [InlineData("08:59", LoadCheckResult.Passed)]
    [InlineData("09:00", LoadCheckResult.Alert)]
    [InlineData("13:59", LoadCheckResult.Alert)]
    [InlineData("14:00", LoadCheckResult.Passed)]
    public void Schedule_WithinTheSameDay_IsAWindowOfStartInclusiveEndExclusive(string time, LoadCheckResult expected) =>
        Assert.Equal(expected, FuelControls.CheckSchedule(Schedule(time, 9, 14)).Result);

    [Theory]
    [InlineData("00:00")]
    [InlineData("12:00")]
    [InlineData("23:59")]
    public void Schedule_WithStartEqualToEnd_HasNoRestriction(string time) =>
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckSchedule(Schedule(time, 22, 22)).Result);

    [Fact]
    public void Schedule_ReportsTheHourAndTheRestrictedWindowWithTheirOrigin()
    {
        var outcome = FuelControls.CheckSchedule(Schedule("23:40"));

        Assert.Equal(
            [
                new LoadCheckValue("Hora de la carga", 23m, "h", LoadCheckValueOrigin.Capture),
                new LoadCheckValue("Inicio del horario restringido", 22m, "h", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Fin del horario restringido", 6m, "h", LoadCheckValueOrigin.ClientSettings),
            ],
            outcome.Values);
    }

    [Fact]
    public void TheFourExplicitMethodsAgreeWithTheDispatcher()
    {
        Assert.Equal(FuelControls.CheckOdometerConsistency(Odometer(1, 2)).Values, FuelControls.Check(LoadControl.OdometerConsistency, Odometer(1, 2)).Values);
        Assert.Equal(FuelControls.CheckActualYield(Yield(400, 50m)).Values, FuelControls.Check(LoadControl.ActualYield, Yield(400, 50m)).Values);
        Assert.Equal(FuelControls.CheckSplitting(Splitting(2m, 10)).Values, FuelControls.Check(LoadControl.Splitting, Splitting(2m, 10)).Values);
        Assert.Equal(FuelControls.CheckSchedule(Schedule("23:00")).Values, FuelControls.Check(LoadControl.Schedule, Schedule("23:00")).Values);
    }
}