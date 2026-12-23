namespace Combustible.Api.Modules.StationsAndPrices.Lookup;

public readonly record struct GeoCoordinate(double Latitude, double Longitude);

/// <summary>Reads encoded polylines and measures how far a place is from a path.</summary>
public static class RouteGeometry
{
    private const double MetersPerDegree = 111_320;

    public static List<GeoCoordinate> Decode(string encoded)
    {
        var points = new List<GeoCoordinate>();
        var index = 0;
        var latitude = 0;
        var longitude = 0;
        while (index < encoded.Length)
        {
            latitude += Next(encoded, ref index);
            longitude += Next(encoded, ref index);
            points.Add(new GeoCoordinate(latitude / 1e5, longitude / 1e5));
        }

        return points;
    }

    /// <summary>Distance to the closest segment and how far along the path that point is, in meters.</summary>
    public static (double Distance, double Along) Closest(IReadOnlyList<GeoCoordinate> path, GeoCoordinate place)
    {
        // Flat projection around the place: accurate enough for the few hundred meters that matter here.
        var scale = Math.Cos(place.Latitude * Math.PI / 180);
        (double X, double Y) Project(GeoCoordinate p) =>
            ((p.Longitude - place.Longitude) * MetersPerDegree * scale, (p.Latitude - place.Latitude) * MetersPerDegree);

        var best = (Distance: double.MaxValue, Along: 0d);
        var walked = 0d;
        for (var i = 1; i < path.Count; i++)
        {
            var (ax, ay) = Project(path[i - 1]);
            var (bx, by) = Project(path[i]);
            var (dx, dy) = (bx - ax, by - ay);
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            var t = length == 0 ? 0 : Math.Clamp(-((ax * dx) + (ay * dy)) / (length * length), 0, 1);
            var (x, y) = (ax + (t * dx), ay + (t * dy));
            var distance = Math.Sqrt((x * x) + (y * y));
            if (distance < best.Distance)
            {
                best = (distance, walked + (t * length));
            }

            walked += length;
        }

        return best;
    }

    private static int Next(string encoded, ref int index)
    {
        var result = 0;
        var shift = 0;
        int chunk;
        do
        {
            chunk = encoded[index++] - 63;
            result |= (chunk & 0x1f) << shift;
            shift += 5;
        }
        while (chunk >= 0x20 && index < encoded.Length);

        return (result & 1) != 0 ? ~(result >> 1) : result >> 1;
    }
}