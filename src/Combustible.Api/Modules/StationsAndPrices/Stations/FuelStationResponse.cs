using System.Linq.Expressions;

namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public record FuelStationResponse(
    Guid Id,
    string? PlaceId,
    string? CreId,
    string Name,
    decimal? Latitude,
    decimal? Longitude,
    FuelStationOrigin Origin)
{
    public static readonly Expression<Func<FuelStation, FuelStationResponse>> Projection = s =>
        new FuelStationResponse(s.Id, s.PlaceId, s.CreId, s.Name, s.Latitude, s.Longitude, s.Origin);
}