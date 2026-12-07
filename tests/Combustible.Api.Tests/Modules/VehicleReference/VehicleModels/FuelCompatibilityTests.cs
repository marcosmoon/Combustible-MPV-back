using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

namespace Combustible.Api.Tests.Modules.VehicleReference.VehicleModels;

public class FuelCompatibilityTests
{
    private static readonly Guid[] Gasoline = [FuelType.MagnaId, FuelType.PremiumId];

    [Theory]
    [InlineData("Gasolina")]
    [InlineData("gasolina")]
    [InlineData("Gasolina / E-Rev")]
    [InlineData("Híbrido")]
    [InlineData("HIBRIDO")]
    [InlineData("  Híbrido  ")]
    public void AllowedFuelTypeIds_GasolineAndHybrid_AllowMagnaAndPremium(string text)
    {
        Assert.Equal(Gasoline, FuelCompatibility.AllowedFuelTypeIds(text));
    }

    [Theory]
    [InlineData("Diesel")]
    [InlineData("DIESEL")]
    [InlineData("Diésel")]
    public void AllowedFuelTypeIds_Diesel_AllowsOnlyDiesel(string text)
    {
        Assert.Equal([FuelType.DieselId], FuelCompatibility.AllowedFuelTypeIds(text));
    }

    [Theory]
    [InlineData("Eléctrico")]
    [InlineData("Gas LP")]
    [InlineData("")]
    [InlineData(null)]
    public void AllowedFuelTypeIds_OtherText_AllowsNothing(string? text)
    {
        Assert.Empty(FuelCompatibility.AllowedFuelTypeIds(text));
    }
}