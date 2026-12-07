namespace Combustible.Api.Modules.VehicleReference.FuelTypes;

public class FuelType
{
    public static readonly Guid MagnaId = new("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d01");
    public static readonly Guid PremiumId = new("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d02");
    public static readonly Guid DieselId = new("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d03");

    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string CneCode { get; init; }
}