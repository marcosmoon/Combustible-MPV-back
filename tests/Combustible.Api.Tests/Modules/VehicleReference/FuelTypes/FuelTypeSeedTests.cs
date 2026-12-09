using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.Tests.Modules.VehicleReference.FuelTypes;

public class FuelTypeSeedTests
{
    [Fact]
    public void Model_SeedsExactlyThreeFuelTypesWithCneCodes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=unused").Options;
        using var context = new AppDbContext(options, new CompanyScope());

        var seed = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(FuelType))!.GetSeedData()
            .Select(row => (Id: (Guid)row["Id"]!, Name: (string)row["Name"]!, CneCode: (string)row["CneCode"]!))
            .ToList();

        Assert.Equal(
            [(FuelType.MagnaId, "Magna", "regular"), (FuelType.PremiumId, "Premium", "premium"), (FuelType.DieselId, "Diésel", "diesel")],
            seed);
    }
}