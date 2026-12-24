using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.Alerts;

public class EstimatedLossCalculatorTests
{
    private static readonly Guid Vehicle = Guid.NewGuid();
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static LossRow Row(LoadControl control, Guid loadId, string time, decimal liters, decimal price, params (string Name, decimal Value)[] values) =>
        new(control, values.Select(v => new LoadCheckValue(v.Name, v.Value, "", LoadCheckValueOrigin.Calculated)).ToList(),
            loadId, Vehicle, Day, TimeOnly.Parse(time), liters, price);

    [Fact]
    public void Tank_CountsLitersAboveTheTankAtThePricePaid()
    {
        var load = Guid.NewGuid();
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.TankCapacity, load, "10:00", 60m, 25m, (FuelControls.LitersName, 60m), (FuelControls.TankName, 50m)),
        ]);

        Assert.Equal((250m, 0m, 250m), (loss.ExcessLitersAmount, loss.OverpriceAmount, loss.Total));
    }

    [Fact]
    public void SameLoadWithTankAndConsumption_CountsTheLargerExcessOnce()
    {
        var load = Guid.NewGuid();
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.TankCapacity, load, "10:00", 60m, 20m, (FuelControls.LitersName, 60m), (FuelControls.TankName, 50m)),
            Row(LoadControl.ExpectedConsumption, load, "10:00", 60m, 20m, (FuelControls.DayLitersName, 60m), (FuelControls.LimitName, 30m)),
        ]);

        Assert.Equal(600m, loss.ExcessLitersAmount);
    }

    [Fact]
    public void Consumption_CountsOncePerVehicleDayEvenWithSeveralLoads()
    {
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.ExpectedConsumption, Guid.NewGuid(), "09:00", 30m, 20m, (FuelControls.DayLitersName, 60m), (FuelControls.LimitName, 40m)),
            Row(LoadControl.ExpectedConsumption, Guid.NewGuid(), "11:00", 30m, 22m, (FuelControls.DayLitersName, 60m), (FuelControls.LimitName, 40m)),
        ]);

        Assert.Equal(440m, loss.ExcessLitersAmount);
    }

    [Theory]
    [InlineData(52, 40, 240)] // 2 L over the tank + 10 L left of the day excess
    [InlineData(70, 30, 400)] // the tank excess already covers the whole day excess
    public void TankAndConsumptionOnDifferentLoadsOfTheDay_DoNotCountTheSameLitersTwice(int tankLoad, int limit, int expected)
    {
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.TankCapacity, Guid.NewGuid(), "09:00", tankLoad, 20m, (FuelControls.LitersName, tankLoad), (FuelControls.TankName, 50m)),
            Row(LoadControl.ExpectedConsumption, Guid.NewGuid(), "11:00", 1m, 20m, (FuelControls.DayLitersName, limit + 12), (FuelControls.LimitName, limit)),
        ]);

        Assert.Equal(expected, loss.ExcessLitersAmount);
    }

    [Fact]
    public void Price_CountsTheOverpriceTimesTheLiters()
    {
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.FuelPrice, Guid.NewGuid(), "10:00", 40m, 26m, (FuelControls.TicketPriceName, 26m), (FuelControls.LimitName, 24.5m)),
        ]);

        Assert.Equal((0m, 60m), (loss.ExcessLitersAmount, loss.OverpriceAmount));
    }

    [Fact]
    public void RowsWithoutTheValuesOrWithoutExcess_CountNothing()
    {
        var loss = EstimatedLossCalculator.Compute([
            Row(LoadControl.TankCapacity, Guid.NewGuid(), "10:00", 40m, 25m),
            Row(LoadControl.FuelPrice, Guid.NewGuid(), "10:00", 40m, 25m, (FuelControls.TicketPriceName, 24m), (FuelControls.LimitName, 24m)),
        ]);

        Assert.Equal(0m, loss.Total);
    }
}