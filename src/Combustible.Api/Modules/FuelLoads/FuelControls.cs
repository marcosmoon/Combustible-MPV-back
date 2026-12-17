namespace Combustible.Api.Modules.FuelLoads;

/// <summary>What a control needs to know about a load; grows as each control gets its formula.</summary>
public record ControlInput(
    Guid? DriverId,
    Guid? VehicleId,
    decimal Liters = 0,
    decimal? TankLiters = null,
    LoadCheckValueOrigin? TankOrigin = null);

public record ControlOutcome(
    LoadCheckResult Result,
    LoadCheckSeverity? Severity,
    string? Reason,
    string? Formula = null,
    IReadOnlyList<LoadCheckValue>? Values = null)
{
    public static ControlOutcome NotEvaluated(string reason) => new(LoadCheckResult.NotEvaluated, null, reason);
}

/// <summary>The three load controls, pure and without a database. Stories 32 and 34 replace the remaining formulas.</summary>
public static class FuelControls
{
    public const string NoDriverReason = "La tarjeta no pertenece a ningún conductor.";
    public const string NoVehicleReason = "El conductor no tiene vehículo habitual.";
    public const string NoTankReason = "El vehículo no tiene capacidad de tanque.";
    public const string NotAvailableYetReason = "Control aún no disponible.";
    public const string TankFormula = "litros > capacidad del tanque";

    public static ControlOutcome CheckTankCapacity(ControlInput input)
    {
        if (MissingData(input) is { } missing)
        {
            return missing;
        }

        if (input.TankLiters is not { } tank || input.TankOrigin is not { } tankOrigin)
        {
            return ControlOutcome.NotEvaluated(NoTankReason);
        }

        // Direct comparison, no tolerance: any liter above the tank is an alert.
        IReadOnlyList<LoadCheckValue> values =
        [
            new("Litros cargados", input.Liters, "L", LoadCheckValueOrigin.Calculated),
            new("Capacidad del tanque", tank, "L", tankOrigin),
        ];
        return input.Liters > tank
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null, TankFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, TankFormula, values);
    }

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