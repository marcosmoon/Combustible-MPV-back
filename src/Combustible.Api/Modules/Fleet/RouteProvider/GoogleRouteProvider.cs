using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Combustible.Api.Modules.Fleet.RouteProvider;

/// <summary>
/// Google Routes and Places adapter. The key comes from <c>RouteProvider:Google:ApiKey</c> (user secrets);
/// without it every call fails with a clear message. Do not configure the key in production until the
/// provider terms allow storing distances and tolls (decision D20).
/// </summary>
public class GoogleRouteProvider(HttpClient http, IConfiguration configuration, ILogger<GoogleRouteProvider> logger) : IRouteProvider
{
    public const string ApiKeySetting = "RouteProvider:Google:ApiKey";
    public const string NotConfiguredMessage = "El proveedor de rutas no está configurado.";
    public const string UnavailableMessage = "El proveedor de rutas no respondió. Intenta de nuevo.";
    public const string NoRouteMessage = "El proveedor de rutas no encontró un camino entre esas ubicaciones.";

    private const string SearchUrl = "https://places.googleapis.com/v1/places:searchText";
    private const string RoutesUrl = "https://routes.googleapis.com/directions/v2:computeRoutes";
    private const string Currency = "MXN";

    public async Task<IReadOnlyList<PlaceCandidate>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        using var document = await PostAsync(
            SearchUrl,
            "places.id,places.displayName,places.formattedAddress,places.location,places.addressComponents",
            new { textQuery = query, languageCode = "es", regionCode = "MX" },
            cancellationToken);

        return Parse(() => ToPlaces(document.RootElement, query));
    }

    private static IReadOnlyList<PlaceCandidate> ToPlaces(JsonElement root, string query)
    {
        if (!root.TryGetProperty("places", out var places))
        {
            return [];
        }

        return places.EnumerateArray()
            .Where(place => place.TryGetProperty("location", out _))
            .Select(place => new PlaceCandidate(
                place.GetProperty("id").GetString()!,
                place.TryGetProperty("displayName", out var name) ? name.GetProperty("text").GetString()! : query,
                place.TryGetProperty("formattedAddress", out var address) ? address.GetString() : null,
                Math.Round(place.GetProperty("location").GetProperty("latitude").GetDecimal(), 6),
                Math.Round(place.GetProperty("location").GetProperty("longitude").GetDecimal(), 6),
                State(place)))
            .ToList();
    }

    private static string? State(JsonElement place) =>
        place.TryGetProperty("addressComponents", out var components)
            ? components.EnumerateArray()
                .Where(c => c.TryGetProperty("types", out var types)
                    && types.EnumerateArray().Any(t => t.GetString() == "administrative_area_level_1"))
                .Select(c => c.GetProperty("longText").GetString())
                .FirstOrDefault()
            : null;

    public async Task<IReadOnlyList<ProviderLeg>> ComputeAsync(
        IReadOnlyList<GeoPoint> points,
        bool avoidTolls,
        CancellationToken cancellationToken)
    {
        using var document = await PostAsync(
            RoutesUrl,
            "routes.legs.distanceMeters,routes.legs.duration,routes.legs.travelAdvisory.tollInfo,routes.legs.polyline.encodedPolyline",
            new
            {
                origin = Waypoint(points[0]),
                destination = Waypoint(points[^1]),
                intermediates = points.Skip(1).SkipLast(1).Select(Waypoint).ToArray(),
                travelMode = "DRIVE",
                extraComputations = new[] { "TOLLS" },
                routeModifiers = new { avoidTolls },
            },
            cancellationToken);

        return Parse(() => ToLegs(document.RootElement, points.Count - 1));
    }

    public async Task<IReadOnlyList<ProviderLeg>> ComputeAlternativesAsync(
        GeoPoint from,
        GeoPoint to,
        bool avoidTolls,
        CancellationToken cancellationToken)
    {
        using var document = await PostAsync(
            RoutesUrl,
            "routes.legs.distanceMeters,routes.legs.duration,routes.legs.travelAdvisory.tollInfo,routes.legs.polyline.encodedPolyline",
            new
            {
                origin = Waypoint(from),
                destination = Waypoint(to),
                travelMode = "DRIVE",
                computeAlternativeRoutes = true,
                extraComputations = new[] { "TOLLS" },
                routeModifiers = new { avoidTolls },
            },
            cancellationToken);

        return Parse(() => document.RootElement.TryGetProperty("routes", out var routes) && routes.GetArrayLength() > 0
            ? routes.EnumerateArray().Select(r => ToLeg(r.GetProperty("legs")[0])).ToList()
            : throw new RouteProviderException(NoRouteMessage));
    }

    private static IReadOnlyList<ProviderLeg> ToLegs(JsonElement root, int expected)
    {
        if (!root.TryGetProperty("routes", out var routes) || routes.GetArrayLength() == 0)
        {
            throw new RouteProviderException(NoRouteMessage);
        }

        var legs = routes[0].GetProperty("legs").EnumerateArray().Select(ToLeg).ToList();
        return legs.Count == expected ? legs : throw new RouteProviderException(NoRouteMessage);
    }

    private static object Waypoint(GeoPoint point) =>
        new { location = new { latLng = new { latitude = point.Latitude, longitude = point.Longitude } } };

    private static ProviderLeg ToLeg(JsonElement leg)
    {
        // Proto3 JSON omits zero values, so a missing distance or duration means zero.
        var meters = leg.TryGetProperty("distanceMeters", out var distance) ? distance.GetInt32() : 0;
        var seconds = leg.TryGetProperty("duration", out var duration)
            ? decimal.Parse(duration.GetString()!.TrimEnd('s'), CultureInfo.InvariantCulture)
            : 0m;
        return new ProviderLeg(Math.Round(meters / 1000m, 2), (int)Math.Ceiling(seconds / 60m), Toll(leg), Polyline(leg));
    }

    private static string? Polyline(JsonElement leg) =>
        leg.TryGetProperty("polyline", out var line) && line.TryGetProperty("encodedPolyline", out var encoded)
            ? encoded.GetString()
            : null;

    private static decimal? Toll(JsonElement leg)
    {
        if (!leg.TryGetProperty("travelAdvisory", out var advisory) || !advisory.TryGetProperty("tollInfo", out var tolls))
        {
            return 0m;
        }

        if (!tolls.TryGetProperty("estimatedPrice", out var prices))
        {
            return null;
        }

        foreach (var price in prices.EnumerateArray())
        {
            if (price.GetProperty("currencyCode").GetString() == Currency)
            {
                var units = price.TryGetProperty("units", out var u) ? decimal.Parse(u.GetString()!, CultureInfo.InvariantCulture) : 0m;
                var nanos = price.TryGetProperty("nanos", out var n) ? n.GetInt32() / 1_000_000_000m : 0m;
                return Math.Round(units + nanos, 2);
            }
        }

        return null;
    }

    private T Parse<T>(Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "Unexpected route provider response.");
            throw new RouteProviderException(UnavailableMessage, ex);
        }
    }

    private async Task<JsonDocument> PostAsync(string url, string fieldMask, object body, CancellationToken cancellationToken)
    {
        if (configuration[ApiKeySetting] is not { Length: > 0 } key)
        {
            throw new RouteProviderException(NotConfiguredMessage);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Add("X-Goog-Api-Key", key);
            request.Headers.Add("X-Goog-FieldMask", fieldMask);
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Route provider call to {Url} failed.", url);
            throw new RouteProviderException(UnavailableMessage, ex);
        }
    }
}