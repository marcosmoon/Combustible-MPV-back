namespace Combustible.Api.Modules.StationsAndPrices.Stations.RegisterStation;

public record ManualStationRequest(
    string? Name,
    Guid? StateId,
    string? CreId,
    decimal? Latitude,
    decimal? Longitude);

public sealed record ManualStationOutcome(
    FuelStationResponse? Station,
    IReadOnlyDictionary<string, string[]>? Errors)
{
    public static ManualStationOutcome Ok(FuelStationResponse station) => new(station, null);

    public static ManualStationOutcome Invalid(IReadOnlyDictionary<string, string[]> errors) => new(null, errors);
}