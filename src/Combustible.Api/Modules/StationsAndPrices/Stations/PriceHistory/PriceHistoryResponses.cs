namespace Combustible.Api.Modules.StationsAndPrices.Stations.PriceHistory;

public record FuelPriceResponse(Guid Id, Guid FuelTypeId, string FuelTypeName, decimal Price, DateTimeOffset EffectiveAt);

/// <summary>The price of one fuel in force on a date; price and instant are null when none had been published yet.</summary>
public record FuelPriceAtDateResponse(Guid FuelTypeId, string FuelTypeName, decimal? Price, DateTimeOffset? EffectiveAt);