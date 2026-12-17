namespace Combustible.Api.Modules.FuelLoads;

/// <summary>What a control needs to know about a load; grows as each control gets its formula.</summary>
public record ControlInput(
    Guid? DriverId,
    Guid? VehicleId,
    decimal Liters = 0,
    decimal? TankLiters = null,
    LoadCheckValueOrigin? TankOrigin = null,
    decimal PricePerLiter = 0,
    decimal? ReferencePrice = null,
    LoadCheckValueOrigin? ReferenceOrigin = null,
    decimal PriceTolerancePercent = 0);

public record ControlOutcome(
    LoadCheckResult Result,
    LoadCheckSeverity? Severity,
    string? Reason,
    string? Formula = null,
    IReadOnlyList<LoadCheckValue>? Values = null)
{
    public static ControlOutcome NotEvaluated(string reason) => new(LoadCheckResult.NotEvaluated, null, reason);
}

/// <summary>The three load controls, pure and without a database. Story 34 replaces the remaining formula.</summary>
public static class FuelControls
{
    public const string NoDriverReason = "La tarjeta no pertenece a ningún conductor.";
    public const string NoVehicleReason = "El conductor no tiene vehículo habitual.";
    public const string NoTankReason = "El vehículo no tiene capacidad de tanque.";
    public const string NotAvailableYetReason = "Control aún no disponible.";
    public const string NoReferencePriceReason = "No hay precio de referencia para la estación ni para su zona.";
    public const string TankFormula = "litros > capacidad del tanque";
    public const string PriceFormula = "precio por litro > referencia × (1 + tolerancia)";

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

    public static ControlOutcome CheckFuelPrice(ControlInput input)
    {
        if (MissingData(input) is { } missing)
        {
            return missing;
        }

        if (input.ReferencePrice is not { } reference || input.ReferenceOrigin is not { } referenceOrigin)
        {
            return ControlOutcome.NotEvaluated(NoReferencePriceReason);
        }

        // The tolerance is a percentage (5 means 5 %). The limit is rounded to the three decimals of the
        // ticket price so what is shown is exactly what was compared; equal to the limit is not an alert.
        var limit = Math.Round(reference * (1 + input.PriceTolerancePercent / 100m), 3, MidpointRounding.AwayFromZero);
        IReadOnlyList<LoadCheckValue> values =
        [
            new("Precio del ticket", input.PricePerLiter, "MXN/L", LoadCheckValueOrigin.Ticket),
            new("Precio de referencia", reference, "MXN/L", referenceOrigin),
            new("Tolerancia de precio", input.PriceTolerancePercent, "%", LoadCheckValueOrigin.ClientSettings),
            new("Límite", limit, "MXN/L", LoadCheckValueOrigin.Calculated),
        ];
        return input.PricePerLiter > limit
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, PriceFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, PriceFormula, values);
    }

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