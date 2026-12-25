namespace Combustible.Api.Modules.FuelLoads;

public enum LoadAuthorization
{
    Authorized,
    Unauthorized,
}

/// <summary>A fuel load captured by a dispatcher, as the card voucher reports it.</summary>
public class FuelLoad
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    /// <summary>The card of the voucher; <c>null</c> when the load was captured by vehicle.</summary>
    public string? CardNumber { get; init; }

    /// <summary>The driver who owned the card at capture time; <c>null</c> when no driver was resolved.</summary>
    public Guid? DriverId { get; set; }

    /// <summary>The driver's usual vehicle at capture time; <c>null</c> when no vehicle was resolved.</summary>
    public Guid? VehicleId { get; set; }

    /// <summary>The vehicle the load was captured with, kept from the first correction on.</summary>
    public Guid? OriginalVehicleId { get; set; }

    public DateTimeOffset? VehicleCorrectedAt { get; set; }

    public string? VehicleCorrectedBy { get; set; }

    /// <summary>The load is on a vehicle other than the one it was captured with.</summary>
    public bool VehicleCorrected => VehicleCorrectedAt is not null && VehicleId != OriginalVehicleId;

    public DateTimeOffset? ReleasedAt { get; set; }

    public string? ReleasedBy { get; set; }

    /// <summary>Why an unauthorized load was released by hand; a released load stays authorized.</summary>
    public string? ReleaseReason { get; set; }

    public Guid FuelStationId { get; init; }

    public DateOnly LoadDate { get; init; }

    /// <summary>Local (Mexico) time of the load; <c>LoadDate</c> stays separate because control 3 groups by day.</summary>
    public TimeOnly LoadTime { get; init; }

    public decimal Amount { get; init; }

    public decimal PricePerLiter { get; init; }

    /// <summary>Liters pumped (captured, or amount / price per liter, 2 decimals), stored so later changes never alter it.</summary>
    public decimal Liters { get; init; }

    /// <summary>Odometer reading in km; <c>null</c> only for loads captured before this field existed.</summary>
    public int? Odometer { get; init; }

    /// <summary>Km driven on the route of the day, when the dispatcher reports it.</summary>
    public decimal? RouteKm { get; init; }

    /// <summary>CFDI ticket UUID in upper case, when the voucher has one; it can be attached after the capture.</summary>
    public string? TicketUuid { get; set; }

    public decimal? TicketAmount { get; set; }

    /// <summary>Pre-validation flags: selfie matches, location is on the station, odometer photo taken with the camera.</summary>
    public bool FaceMatch { get; init; }

    public bool GpsOnStation { get; init; }

    public bool OdometerPhoto { get; init; }

    /// <summary>Unauthorized when a blocking pre-authorization control alerted; such a load is not reconciled.</summary>
    public LoadAuthorization Authorization { get; set; }

    /// <summary>What the load was evaluated with; <c>null</c> only for loads captured before this field existed.</summary>
    public LoadSnapshot? Snapshot { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}