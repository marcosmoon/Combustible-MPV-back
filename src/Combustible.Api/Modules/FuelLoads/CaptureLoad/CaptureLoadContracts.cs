namespace Combustible.Api.Modules.FuelLoads.CaptureLoad;

public record CaptureFuelLoadRequest(
    string? CardNumber,
    Guid? FuelStationId,
    DateOnly? LoadDate,
    decimal? Amount,
    decimal? PricePerLiter);

public record FuelLoadResponse(
    Guid Id,
    string CardNumber,
    Guid FuelStationId,
    string FuelStationName,
    DateOnly LoadDate,
    decimal Amount,
    decimal PricePerLiter,
    decimal Liters,
    Guid? DriverId,
    string? DriverName,
    Guid? VehicleId,
    string? VehiclePlate,
    FuelLoadLink LoadLink,
    LoadCheckResult Evaluation,
    IReadOnlyList<LoadCheckResponse> Checks);