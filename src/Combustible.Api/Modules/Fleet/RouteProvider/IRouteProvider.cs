namespace Combustible.Api.Modules.Fleet.RouteProvider;

public sealed record GeoPoint(decimal Latitude, decimal Longitude);

public sealed record PlaceCandidate(string PlaceId, string Name, string? Address, decimal Latitude, decimal Longitude, string? State = null);

/// <summary>One leg of a calculated route. <c>TollAmount</c> is 0 without tolls and null when there are tolls of unknown price.</summary>
public sealed record ProviderLeg(decimal DistanceKm, int Minutes, decimal? TollAmount, string? Polyline = null);

/// <summary>External maps provider: address search and road routes. Replaceable per provider or country.</summary>
public interface IRouteProvider
{
    Task<IReadOnlyList<PlaceCandidate>> SearchAsync(string query, CancellationToken cancellationToken);

    /// <summary>One leg per consecutive pair of <paramref name="points"/>, in order.</summary>
    Task<IReadOnlyList<ProviderLeg>> ComputeAsync(IReadOnlyList<GeoPoint> points, bool avoidTolls, CancellationToken cancellationToken);

    /// <summary>Different ways between two points: the default one first and up to three more.</summary>
    Task<IReadOnlyList<ProviderLeg>> ComputeAlternativesAsync(GeoPoint from, GeoPoint to, bool avoidTolls, CancellationToken cancellationToken);
}

/// <summary>The provider is not configured, unreachable, or could not answer. The message is safe to show to the user.</summary>
public sealed class RouteProviderException(string message, Exception? inner = null) : Exception(message, inner);