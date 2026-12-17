using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

public class FuelControlsTests
{
    private static readonly ControlInput WithoutDriver = new(null, null);
    private static readonly ControlInput WithoutVehicle = new(Guid.NewGuid(), null);
    private static readonly ControlInput Complete = new(Guid.NewGuid(), Guid.NewGuid());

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

    [Theory]
    [MemberData(nameof(AllControls))]
    public void WithDriverAndVehicle_IsNotEvaluatedBecauseTheControlIsNotAvailableYet(LoadControl control)
    {
        var outcome = FuelControls.Check(control, Complete);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal("Control aún no disponible.", outcome.Reason);
    }

    [Fact]
    public void TheThreeExplicitMethodsAgreeWithTheDispatcher()
    {
        Assert.Equal(FuelControls.CheckTankCapacity(Complete), FuelControls.Check(LoadControl.TankCapacity, Complete));
        Assert.Equal(FuelControls.CheckFuelPrice(WithoutDriver), FuelControls.Check(LoadControl.FuelPrice, WithoutDriver));
        Assert.Equal(
            FuelControls.CheckExpectedConsumption(WithoutVehicle),
            FuelControls.Check(LoadControl.ExpectedConsumption, WithoutVehicle));
    }
}