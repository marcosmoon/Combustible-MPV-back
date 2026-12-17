namespace Combustible.Api.Modules.FuelLoads;

/// <summary>How completely a load is tied to a driver and vehicle; derived, never stored.</summary>
public enum FuelLoadLink
{
    Complete,
    WithoutDriver,
    WithoutVehicle,
}

public static class FuelLoadLinkRules
{
    public static FuelLoadLink Of(Guid? driverId, Guid? vehicleId) =>
        driverId is null ? FuelLoadLink.WithoutDriver
        : vehicleId is null ? FuelLoadLink.WithoutVehicle
        : FuelLoadLink.Complete;
}