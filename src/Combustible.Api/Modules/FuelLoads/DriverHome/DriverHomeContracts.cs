namespace Combustible.Api.Modules.FuelLoads.DriverHome;

/// <summary>What the driver sees when opening the app. <c>CardLastDigits</c>: the full number never leaves the server.</summary>
public record DriverHomeResponse(
    string DriverName,
    string CompanyName,
    DriverHomeVehicle? Vehicle,
    string? CardLastDigits,
    IReadOnlyList<PendingTicketLoad> PendingTickets);

public record DriverHomeVehicle(Guid Id, string Plate, string FuelType, decimal TankLiters);

/// <summary>An authorized load without ticket; <c>DueDate</c> is the last day to attach it.</summary>
public record PendingTicketLoad(Guid LoadId, DateOnly LoadDate, TimeOnly LoadTime, string StationName, decimal Liters, decimal Amount, DateOnly DueDate);