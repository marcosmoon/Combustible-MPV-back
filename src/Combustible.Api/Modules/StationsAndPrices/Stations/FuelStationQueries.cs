using Combustible.Api.Data;

namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public static class FuelStationQueries
{
    /// <summary>Projects stations with the state and municipality names used by the screens.</summary>
    public static IQueryable<FuelStationResponse> ToResponse(this IQueryable<FuelStation> stations, AppDbContext db) =>
        from s in stations
        join state0 in db.States on s.StateId equals (Guid?)state0.Id into states
        from state in states.DefaultIfEmpty()
        join municipality0 in db.GeoMunicipalities on s.MunicipalityId equals (Guid?)municipality0.Id into municipalities
        from municipality in municipalities.DefaultIfEmpty()
        select new FuelStationResponse(
            s.Id,
            s.PlaceId,
            s.CreId,
            s.Name,
            s.Latitude,
            s.Longitude,
            s.StateId,
            state.Name,
            s.MunicipalityId,
            municipality.Name,
            // The zone of a station is its state; screens show this value and never derive it.
            state.Name,
            s.Origin);
}