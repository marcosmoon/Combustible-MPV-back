namespace Combustible.Api.Modules.FuelLoads;

/// <summary>A fuel load captured by a dispatcher, as the card voucher reports it.</summary>
public class FuelLoad
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string CardNumber { get; init; }

    /// <summary>The driver who owned the card at capture time; <c>null</c> when no driver was resolved.</summary>
    public Guid? DriverId { get; init; }

    /// <summary>The driver's usual vehicle at capture time; <c>null</c> when no vehicle was resolved.</summary>
    public Guid? VehicleId { get; init; }

    public Guid FuelStationId { get; init; }

    public DateOnly LoadDate { get; init; }

    public decimal Amount { get; init; }

    public decimal PricePerLiter { get; init; }

    /// <summary>Liters pumped (amount / price per liter, 2 decimals), stored so later changes never alter it.</summary>
    public decimal Liters { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}