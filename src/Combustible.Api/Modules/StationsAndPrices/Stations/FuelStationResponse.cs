namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public record FuelStationResponse(
    Guid Id,
    string? PlaceId,
    string? CreId,
    string Name,
    decimal? Latitude,
    decimal? Longitude,
    Guid? StateId,
    string? StateName,
    Guid? MunicipalityId,
    string? MunicipalityName,
    string? ZoneName,
    FuelStationOrigin Origin);