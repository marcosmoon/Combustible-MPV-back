using Combustible.Api.Modules.StationsAndPrices.Lookup;

namespace Combustible.Api.Tests.Modules.StationsAndPrices;

public class RouteGeometryTests
{
    [Fact]
    public void Decode_ReadsTheEncodedPoints()
    {
        // Example of the encoded polyline format documentation.
        var points = RouteGeometry.Decode("_p~iF~ps|U_ulLnnqC_mqNvxq`@");

        Assert.Equal([new(38.5, -120.2), new(40.7, -120.95), new(43.252, -126.453)], points);
    }

    [Fact]
    public void Closest_MeasuresTheDistanceAndTheWayAlong()
    {
        GeoCoordinate[] path = [new(19, -99), new(19.1, -99)];

        var (distance, along) = RouteGeometry.Closest(path, new(19.05, -99.001));

        Assert.InRange(distance, 100, 110);
        Assert.InRange(along, 5_500, 5_600);
    }
}