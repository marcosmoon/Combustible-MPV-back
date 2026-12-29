using Combustible.Api.Modules.Alerts;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

public class AlertDescriptionsTests
{
    [Fact]
    public void EveryControlHasASentence() =>
        Assert.All(Enum.GetValues<LoadControl>(), control => Assert.EndsWith(".", AlertDescriptions.Of(control)));
}