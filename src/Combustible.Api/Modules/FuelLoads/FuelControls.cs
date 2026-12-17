namespace Combustible.Api.Modules.FuelLoads;

/// <summary>What a control needs to know about a load; grows as each control gets its formula.</summary>
public record ControlInput(Guid? DriverId, Guid? VehicleId);

public record ControlOutcome(LoadCheckResult Result, LoadCheckSeverity? Severity, string? Reason)
{
    public static ControlOutcome NotEvaluated(string reason) => new(LoadCheckResult.NotEvaluated, null, reason);
}

/// <summary>The three load controls, pure and without a database. Stories 31, 32 and 34 replace each method's formula.</summary>
public static class FuelControls
{
    public const string NoDriverReason = "La tarjeta no pertenece a ningún conductor.";
    public const string NoVehicleReason = "El conductor no tiene vehículo habitual.";
    public const string NotAvailableYetReason = "Control aún no disponible.";

    public static ControlOutcome CheckTankCapacity(ControlInput input) => MissingData(input) ?? NotAvailableYet();

    public static ControlOutcome CheckFuelPrice(ControlInput input) => MissingData(input) ?? NotAvailableYet();

    public static ControlOutcome CheckExpectedConsumption(ControlInput input) => MissingData(input) ?? NotAvailableYet();

    public static ControlOutcome Check(LoadControl control, ControlInput input) => control switch
    {
        LoadControl.TankCapacity => CheckTankCapacity(input),
        LoadControl.FuelPrice => CheckFuelPrice(input),
        LoadControl.ExpectedConsumption => CheckExpectedConsumption(input),
        _ => throw new ArgumentOutOfRangeException(nameof(control)),
    };

    private static ControlOutcome? MissingData(ControlInput input) =>
        input.DriverId is null ? ControlOutcome.NotEvaluated(NoDriverReason)
        : input.VehicleId is null ? ControlOutcome.NotEvaluated(NoVehicleReason)
        : null;

    private static ControlOutcome NotAvailableYet() => ControlOutcome.NotEvaluated(NotAvailableYetReason);
}