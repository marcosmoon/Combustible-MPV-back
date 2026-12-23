namespace Combustible.Api.Modules.FuelLoads.CaptureLoad;

/// <summary>Body of the capture and of the preview. Exactly one of card/vehicle and one of liters/amount.</summary>
public record CaptureFuelLoadRequest(
    string? CardNumber,
    Guid? VehicleId,
    Guid? FuelStationId,
    DateOnly? LoadDate,
    TimeOnly? LoadTime,
    decimal? Liters,
    decimal? Amount,
    decimal? PricePerLiter,
    int? Odometer,
    decimal? RouteKm,
    string? TicketUuid,
    decimal? TicketAmount,
    bool? FaceMatch,
    bool? GpsOnStation,
    bool? OdometerPhoto);

/// <summary>Body of <c>PUT /api/fuel-loads/{id}/ticket</c>; the amount defaults to the load amount.</summary>
public record AttachTicketRequest(string? TicketUuid, decimal? TicketAmount);

/// <summary>Body of <c>PUT /api/fuel-loads/{id}/vehicle</c>.</summary>
public record CorrectVehicleRequest(Guid? VehicleId);

/// <summary>Body of <c>PUT /api/fuel-loads/{id}/release</c>.</summary>
public record ReleaseLoadRequest(string? Reason);

public record FuelLoadResponse(
    Guid Id,
    string? CardNumber,
    Guid FuelStationId,
    string FuelStationName,
    DateOnly LoadDate,
    TimeOnly LoadTime,
    decimal Amount,
    decimal PricePerLiter,
    decimal Liters,
    int? Odometer,
    decimal? RouteKm,
    string? TicketUuid,
    decimal? TicketAmount,
    bool HasTicket,
    bool FaceMatch,
    bool GpsOnStation,
    bool OdometerPhoto,
    LoadAuthorization Authorization,
    Guid? DriverId,
    string? DriverName,
    Guid? VehicleId,
    string? VehiclePlate,
    FuelLoadLink LoadLink,
    LoadCheckResult Evaluation,
    decimal? AmountCap,
    int AlertCount,
    IReadOnlyList<LoadCheckResponse> Checks,
    bool VehicleCorrected,
    DateTimeOffset? ReleasedAt,
    string? ReleasedBy,
    string? ReleaseReason);