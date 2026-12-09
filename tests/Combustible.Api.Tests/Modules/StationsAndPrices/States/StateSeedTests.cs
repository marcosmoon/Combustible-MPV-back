using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.StationsAndPrices.States;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.Tests.Modules.StationsAndPrices.States;

public class StateSeedTests
{
    private static List<(Guid Id, string CveEnt, string Name)> LoadSeed()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=unused").Options;
        using var context = new AppDbContext(options, new CompanyScope());

        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(State))!.GetSeedData()
            .Select(row => (Id: (Guid)row["Id"]!, CveEnt: (string)row["CveEnt"]!, Name: (string)row["Name"]!))
            .ToList();
    }

    [Fact]
    public void Model_SeedsThirtyTwoStatesWithEachCveEntOnce()
    {
        var seed = LoadSeed();

        var expectedKeys = Enumerable.Range(1, 32).Select(n => n.ToString("D2"));
        Assert.Equal(32, seed.Count);
        Assert.Equal(expectedKeys, seed.Select(s => s.CveEnt).Order());
    }

    [Fact]
    public void Model_SeedsUniqueIds()
    {
        var seed = LoadSeed();

        Assert.Equal(32, seed.Select(s => s.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("09", "Ciudad de México")]
    [InlineData("15", "México")]
    [InlineData("30", "Veracruz de Ignacio de la Llave")]
    public void Model_SeedsOfficialInegiNames(string cveEnt, string expectedName)
    {
        var seed = LoadSeed();

        Assert.Equal(expectedName, seed.Single(s => s.CveEnt == cveEnt).Name);
    }
}