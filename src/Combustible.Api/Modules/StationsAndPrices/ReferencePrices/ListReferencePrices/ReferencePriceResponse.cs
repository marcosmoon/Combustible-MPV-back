namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices.ListReferencePrices;

public record ReferencePriceResponse(
    Guid Id,
    Guid StateId,
    string StateName,
    Guid FuelTypeId,
    string FuelTypeName,
    DateOnly CutoffDate,
    decimal Price,
    ReferencePriceOrigin Origin,
    int StationCount);