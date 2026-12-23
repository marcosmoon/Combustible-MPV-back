using Combustible.Api.Modules.Fleet.RouteProvider;

namespace Combustible.Api.IntegrationTests;

/// <summary>Every leg is 205 km, 60 minutes and MXN 100 of tolls unless a test says otherwise.</summary>
public sealed class FakeRouteProvider : IRouteProvider
{
    public decimal LegKm { get; set; }

    public decimal? LegToll { get; set; }

    public bool Unavailable { get; set; }

    public int ComputeCalls { get; private set; }

    public bool LastAvoidTolls { get; private set; }

    public void Reset()
    {
        LegKm = 205m;
        LegToll = 100m;
        Unavailable = false;
        ComputeCalls = 0;
        LastAvoidTolls = false;
    }

    public Task<IReadOnlyList<PlaceCandidate>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        return Task.FromResult<IReadOnlyList<PlaceCandidate>>([new PlaceCandidate("place-1", query, "Puebla, Pue.", 19.04m, -98.2m)]);
    }

    public Task<IReadOnlyList<ProviderLeg>> ComputeAsync(
        IReadOnlyList<GeoPoint> points,
        bool avoidTolls,
        CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        ComputeCalls++;
        LastAvoidTolls = avoidTolls;
        return Task.FromResult<IReadOnlyList<ProviderLeg>>(
            Enumerable.Range(0, points.Count - 1).Select(_ => new ProviderLeg(LegKm, 60, LegToll)).ToList());
    }

    /// <summary>The usual way and one 20 km longer without tolls.</summary>
    public Task<IReadOnlyList<ProviderLeg>> ComputeAlternativesAsync(
        GeoPoint from,
        GeoPoint to,
        bool avoidTolls,
        CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        return Task.FromResult<IReadOnlyList<ProviderLeg>>([new ProviderLeg(LegKm, 60, LegToll), new ProviderLeg(LegKm + 20, 80, 0m)]);
    }

    private void ThrowIfUnavailable()
    {
        if (Unavailable)
        {
            throw new RouteProviderException(GoogleRouteProvider.UnavailableMessage);
        }
    }
}