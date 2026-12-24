using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

public class FuelControlsTests
{
    private static readonly ControlInput WithoutDriver = new(null, null);
    private static readonly ControlInput WithoutVehicle = new(Guid.NewGuid(), null);
    private static readonly ControlInput Complete = new(Guid.NewGuid(), Guid.NewGuid());

    private static ControlInput WithTank(decimal liters, decimal? tank, LoadCheckValueOrigin? origin = LoadCheckValueOrigin.Catalog) =>
        new(Guid.NewGuid(), Guid.NewGuid(), liters, tank, origin);

    public static TheoryData<LoadControl> AllControls => new(
        LoadControl.TankCapacity, LoadControl.FuelPrice, LoadControl.ExpectedConsumption);

    [Theory]
    [MemberData(nameof(AllControls))]
    public void WithoutDriver_IsNotEvaluatedWithTheDriverReason(LoadControl control)
    {
        var outcome = FuelControls.Check(control, WithoutDriver);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("La tarjeta no pertenece a ningún conductor.", outcome.Reason);
        Assert.Null(outcome.Severity);
    }

    [Theory]
    [MemberData(nameof(AllControls))]
    public void WithDriverButNoVehicle_IsNotEvaluatedWithTheVehicleReason(LoadControl control)
    {
        var outcome = FuelControls.Check(control, WithoutVehicle);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("El conductor no tiene vehículo habitual.", outcome.Reason);
    }

    [Fact]
    public void ExpectedConsumption_WithDriverAndVehicleButNoPreviousLoad_IsNotEvaluatedAsFirstLoad()
    {
        var outcome = FuelControls.Check(LoadControl.ExpectedConsumption, Complete);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("Es la primera carga del vehículo, no hay carga anterior.", outcome.Reason);
        Assert.Null(outcome.Values);
    }

    [Fact]
    public void TheThreeExplicitMethodsAgreeWithTheDispatcher()
    {
        Assert.Equal(FuelControls.CheckTankCapacity(WithoutVehicle), FuelControls.Check(LoadControl.TankCapacity, WithoutVehicle));
        Assert.Equal(
            FuelControls.CheckTankCapacity(WithTank(80m, 60m)).Values,
            FuelControls.Check(LoadControl.TankCapacity, WithTank(80m, 60m)).Values);
        Assert.Equal(FuelControls.CheckFuelPrice(WithoutDriver), FuelControls.Check(LoadControl.FuelPrice, WithoutDriver));
        Assert.Equal(
            FuelControls.CheckExpectedConsumption(WithoutVehicle),
            FuelControls.Check(LoadControl.ExpectedConsumption, WithoutVehicle));
    }

    [Fact]
    public void TankCapacity_WithMoreLitersThanTheCatalogTank_IsACriticalAlertWithValuesAndOrigin()
    {
        var outcome = FuelControls.CheckTankCapacity(WithTank(80m, 60m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Critical, outcome.Severity);
        Assert.Null(outcome.Reason);
        Assert.Equal("litros > capacidad del tanque", outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Litros cargados", 80m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Capacidad del tanque", 60m, "L", LoadCheckValueOrigin.Catalog),
            ],
            outcome.Values);
    }

    [Fact]
    public void TankCapacity_WithLitersEqualToTheTank_PassesBecauseThereIsNoTolerance()
    {
        var outcome = FuelControls.CheckTankCapacity(WithTank(60m, 60m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal("litros > capacidad del tanque", outcome.Formula);
        Assert.Equal(2, outcome.Values!.Count);
    }

    [Fact]
    public void TankCapacity_OneHundredthOverTheTank_IsAnAlert()
    {
        var outcome = FuelControls.CheckTankCapacity(WithTank(60.01m, 60m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
    }

    [Fact]
    public void TankCapacity_WithAnAdjustedTank_PassesAndKeepsTheAdjustedOrigin()
    {
        var outcome = FuelControls.CheckTankCapacity(WithTank(50m, 60m, LoadCheckValueOrigin.Adjusted));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(LoadCheckValueOrigin.Adjusted, outcome.Values![1].Origin);
        Assert.Equal(60m, outcome.Values[1].Value);
    }

    [Fact]
    public void TankCapacity_WithoutTank_IsNotEvaluatedWithItsReason()
    {
        var outcome = FuelControls.CheckTankCapacity(WithTank(50m, null, null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("El vehículo no tiene capacidad de tanque.", outcome.Reason);
        Assert.Null(outcome.Values);
        Assert.Null(outcome.Formula);
    }

    private static ControlInput WithPrice(
        decimal price,
        decimal? reference,
        decimal tolerance = 5m,
        LoadCheckValueOrigin? origin = LoadCheckValueOrigin.Station) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            PricePerLiter: price,
            ReferencePrice: reference,
            ReferenceOrigin: origin,
            PriceTolerancePercent: tolerance);

    [Theory]
    [InlineData(24, 26, LoadCheckResult.Passed)]
    [InlineData(26, 24, LoadCheckResult.Passed)]
    [InlineData(24, 24, LoadCheckResult.Alert)]
    public void Price_IsComparedAgainstTheHigherOfThePreviousAndTheDayPrice(int ofTheDay, int previous, LoadCheckResult expected)
    {
        var input = WithPrice(26.5m, ofTheDay) with { PreviousReferencePrice = previous };

        Assert.Equal(expected, FuelControls.CheckFuelPrice(input).Result);
    }

    [Fact]
    public void FuelPrice_TenPercentOverTheReferenceWithFivePercentTolerance_IsAMediumAlertWithValuesAndStationOrigin()
    {
        var outcome = FuelControls.CheckFuelPrice(WithPrice(26.4m, 24m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Null(outcome.Reason);
        Assert.Equal("precio por litro > referencia × (1 + tolerancia)", outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Precio del ticket", 26.4m, "MXN/L", LoadCheckValueOrigin.Ticket),
                new LoadCheckValue("Precio de referencia", 24m, "MXN/L", LoadCheckValueOrigin.Station),
                new LoadCheckValue("Tolerancia de precio", 5m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Límite", 25.2m, "MXN/L", LoadCheckValueOrigin.Calculated),
            ],
            outcome.Values);
    }

    [Fact]
    public void FuelPrice_EqualToTheLimit_Passes()
    {
        var outcome = FuelControls.CheckFuelPrice(WithPrice(25.2m, 24m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Equal(4, outcome.Values!.Count);
    }

    [Fact]
    public void FuelPrice_OneThousandthOverTheLimit_IsAnAlert()
    {
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckFuelPrice(WithPrice(25.201m, 24m)).Result);
    }

    [Fact]
    public void FuelPrice_WithZeroTolerance_AlertsAnyPriceAboveTheReference()
    {
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckFuelPrice(WithPrice(24m, 24m, 0m)).Result);
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckFuelPrice(WithPrice(24.001m, 24m, 0m)).Result);
    }

    [Fact]
    public void FuelPrice_RoundsTheLimitToThreeDecimalsAndComparesAgainstTheRoundedLimit()
    {
        // 23.025 x 1.05 = 24.17625 -> 24.176
        var outcome = FuelControls.CheckFuelPrice(WithPrice(24.176m, 23.025m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(24.176m, outcome.Values![3].Value);
    }

    [Fact]
    public void FuelPrice_WithAZoneReference_KeepsTheZoneOrigin()
    {
        var outcome = FuelControls.CheckFuelPrice(WithPrice(30m, 24m, origin: LoadCheckValueOrigin.Zone));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckValueOrigin.Zone, outcome.Values![1].Origin);
    }

    [Fact]
    public void FuelPrice_WithoutReference_IsNotEvaluatedWithItsReason()
    {
        var outcome = FuelControls.CheckFuelPrice(WithPrice(30m, null, origin: null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("No hay precio de referencia para la estación ni para su zona.", outcome.Reason);
        Assert.Null(outcome.Values);
        Assert.Null(outcome.Formula);
    }

    [Fact]
    public void FuelPrice_WithoutDriverOrVehicle_KeepsTheExistingReasonsEvenWithAReference()
    {
        var withoutDriver = FuelControls.CheckFuelPrice(new ControlInput(null, null, PricePerLiter: 30m, ReferencePrice: 24m, ReferenceOrigin: LoadCheckValueOrigin.Station));
        var withoutVehicle = FuelControls.CheckFuelPrice(new ControlInput(Guid.NewGuid(), null, PricePerLiter: 30m, ReferencePrice: 24m, ReferenceOrigin: LoadCheckValueOrigin.Station));

        Assert.Equal("La tarjeta no pertenece a ningún conductor.", withoutDriver.Reason);
        Assert.Equal("El conductor no tiene vehículo habitual.", withoutVehicle.Reason);
    }

    [Fact]
    public void FuelPrice_WithDriverAndVehicleButNoReference_IsNotEvaluatedByTheDispatcherToo()
    {
        Assert.Equal(
            "No hay precio de referencia para la estación ni para su zona.",
            FuelControls.Check(LoadControl.FuelPrice, Complete).Reason);
    }

    [Fact]
    public void TankCapacity_WithoutDriverOrVehicle_KeepsTheExistingReasonsEvenWithATank()
    {
        var withoutDriver = FuelControls.CheckTankCapacity(new ControlInput(null, null, 80m, 60m, LoadCheckValueOrigin.Catalog));
        var withoutVehicle = FuelControls.CheckTankCapacity(new ControlInput(Guid.NewGuid(), null, 80m, 60m, LoadCheckValueOrigin.Catalog));

        Assert.Equal("La tarjeta no pertenece a ningún conductor.", withoutDriver.Reason);
        Assert.Equal("El conductor no tiene vehículo habitual.", withoutVehicle.Reason);
    }

    private static readonly DateOnly Day = new(2026, 3, 1);

    private static ControlInput WithConsumption(
        decimal groupLiters,
        DateOnly? previous,
        decimal tolerance = 20m,
        LoadCheckValueOrigin kmPerDayOrigin = LoadCheckValueOrigin.CompanyDefault,
        decimal kmPerDay = 120m,
        decimal kmPerLiter = 15m) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            LoadDate: Day,
            PreviousLoadDate: previous,
            GroupLiters: groupLiters,
            KmPerDay: kmPerDay,
            KmPerDayOrigin: kmPerDayOrigin,
            KmPerLiter: kmPerLiter,
            KmPerLiterOrigin: LoadCheckValueOrigin.Catalog,
            PerformanceTolerancePercent: tolerance);

    [Fact]
    public void ExpectedConsumption_AboveTheLimit_IsAMediumAlertWithAllValuesAndOrigins()
    {
        var outcome = FuelControls.CheckExpectedConsumption(WithConsumption(19.21m, Day.AddDays(-2)));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(LoadCheckSeverity.Medium, outcome.Severity);
        Assert.Null(outcome.Reason);
        Assert.Equal("litros del día > litros esperados × (1 + tolerancia)", outcome.Formula);
        Assert.Equal(
            [
                new LoadCheckValue("Litros cargados del día", 19.21m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Días desde la carga anterior", 2m, "días", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Km por día", 120m, "km/día", LoadCheckValueOrigin.CompanyDefault),
                new LoadCheckValue("Rendimiento", 15m, "km/L", LoadCheckValueOrigin.Catalog),
                new LoadCheckValue("Litros esperados", 16m, "L", LoadCheckValueOrigin.Calculated),
                new LoadCheckValue("Tolerancia de rendimiento", 20m, "%", LoadCheckValueOrigin.ClientSettings),
                new LoadCheckValue("Límite", 19.2m, "L", LoadCheckValueOrigin.Calculated),
            ],
            outcome.Values);
    }

    [Theory]
    [InlineData(19.2)]
    [InlineData(10)]
    public void ExpectedConsumption_AtOrBelowTheLimit_Passes(double liters)
    {
        var outcome = FuelControls.CheckExpectedConsumption(WithConsumption((decimal)liters, Day.AddDays(-2)));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Null(outcome.Severity);
        Assert.Null(outcome.Reason);
        Assert.Equal(7, outcome.Values!.Count);
    }

    [Fact]
    public void ExpectedConsumption_WithAVehicleKmPerDay_UsesItAndReportsTheVehicleOrigin()
    {
        var outcome = FuelControls.CheckExpectedConsumption(
            WithConsumption(10m, Day.AddDays(-2), kmPerDayOrigin: LoadCheckValueOrigin.Vehicle, kmPerDay: 60m));

        Assert.Equal(LoadCheckResult.Alert, outcome.Result);
        Assert.Equal(new LoadCheckValue("Km por día", 60m, "km/día", LoadCheckValueOrigin.Vehicle), outcome.Values![2]);
        Assert.Equal(8m, outcome.Values[4].Value);
        Assert.Equal(9.6m, outcome.Values[6].Value);
    }

    [Fact]
    public void ExpectedConsumption_RoundsExpectedAndLimitToTwoDecimals()
    {
        // 3 days × 100 km ÷ 7 km/L = 42.857... → 42.86; limit 42.86 × 1.1 = 47.146 → 47.15.
        var outcome = FuelControls.CheckExpectedConsumption(
            WithConsumption(47.15m, Day.AddDays(-3), tolerance: 10m, kmPerDay: 100m, kmPerLiter: 7m));

        Assert.Equal(42.86m, outcome.Values![4].Value);
        Assert.Equal(47.15m, outcome.Values[6].Value);
        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
    }

    [Fact]
    public void ExpectedConsumption_WithRouteKm_ExpectsTheLitersOfTheRouteInsteadOfTheKmPerDay()
    {
        // 600 km ÷ 15 km/L = 40 L; limit 48 L. With 120 km/day over 2 days it would have been 19.2 L.
        var input = WithConsumption(48m, Day.AddDays(-2)) with { RouteKm = 600m };

        var outcome = FuelControls.CheckExpectedConsumption(input);

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(new LoadCheckValue("Distancia de la ruta", 600m, "km", LoadCheckValueOrigin.Capture), outcome.Values![2]);
        Assert.Equal(40m, outcome.Values[4].Value);
        Assert.Equal(48m, outcome.Values[6].Value);
    }

    [Fact]
    public void ExpectedConsumption_WithARouteShorterThanTheDaysSinceThePreviousLoad_KeepsTheKmPerDay()
    {
        // 5 days × 120 km = 600 km; the 100 km route of the load day must not shrink what those days allow.
        var input = WithConsumption(48m, Day.AddDays(-5)) with { RouteKm = 100m };

        var outcome = FuelControls.CheckExpectedConsumption(input);

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(new LoadCheckValue("Km por día", 120m, "km/día", LoadCheckValueOrigin.CompanyDefault), outcome.Values![2]);
        Assert.Equal(40m, outcome.Values[4].Value);
    }

    [Fact]
    public void ExpectedConsumption_CountsCalendarDaysAcrossMonths()
    {
        var outcome = FuelControls.CheckExpectedConsumption(WithConsumption(1m, new DateOnly(2026, 1, 30)));

        Assert.Equal(30m, outcome.Values![1].Value);
    }

    [Fact]
    public void ExpectedConsumption_WithoutPerformance_IsNotEvaluatedWithItsReason()
    {
        var input = WithConsumption(10m, Day.AddDays(-2)) with { KmPerLiter = null, KmPerLiterOrigin = null };

        var outcome = FuelControls.CheckExpectedConsumption(input);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoPerformanceReason, outcome.Reason);
    }

    [Fact]
    public void ExpectedConsumption_WithoutDriverOrVehicle_KeepsTheExistingReasonsEvenWithAPreviousLoad()
    {
        var noDriver = WithConsumption(10m, Day.AddDays(-2)) with { DriverId = null, VehicleId = null };
        var noVehicle = WithConsumption(10m, Day.AddDays(-2)) with { VehicleId = null };

        Assert.Equal(FuelControls.NoDriverReason, FuelControls.CheckExpectedConsumption(noDriver).Reason);
        Assert.Equal(FuelControls.NoVehicleReason, FuelControls.CheckExpectedConsumption(noVehicle).Reason);
    }
}