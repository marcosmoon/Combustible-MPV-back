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

    public static TheoryData<LoadControl> PendingControls => new(LoadControl.FuelPrice, LoadControl.ExpectedConsumption);

    [Theory]
    [MemberData(nameof(PendingControls))]
    public void WithDriverAndVehicle_IsNotEvaluatedBecauseTheControlIsNotAvailableYet(LoadControl control)
    {
        var outcome = FuelControls.Check(control, Complete);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("Control aún no disponible.", outcome.Reason);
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

    [Fact]
    public void TankCapacity_WithoutDriverOrVehicle_KeepsTheExistingReasonsEvenWithATank()
    {
        var withoutDriver = FuelControls.CheckTankCapacity(new ControlInput(null, null, 80m, 60m, LoadCheckValueOrigin.Catalog));
        var withoutVehicle = FuelControls.CheckTankCapacity(new ControlInput(Guid.NewGuid(), null, 80m, 60m, LoadCheckValueOrigin.Catalog));

        Assert.Equal("La tarjeta no pertenece a ningún conductor.", withoutDriver.Reason);
        Assert.Equal("El conductor no tiene vehículo habitual.", withoutVehicle.Reason);
    }
}