namespace Combustible.Api.Modules.FuelLoads;

/// <summary>A fuel load captured by a dispatcher, as the card voucher reports it.</summary>
public class FuelLoad
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public required string CardNumber { get; init; }

    public Guid FuelStationId { get; init; }

    public DateOnly LoadDate { get; init; }

    public decimal Amount { get; init; }

    public decimal PricePerLiter { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }
}