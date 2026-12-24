using System.Globalization;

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
    decimal PriceTolerancePercent = 0,
    DateOnly? LoadDate = null,
    DateOnly? PreviousLoadDate = null,
    decimal GroupLiters = 0,
    decimal? KmPerDay = null,
    LoadCheckValueOrigin? KmPerDayOrigin = null,
    decimal? KmPerLiter = null,
    LoadCheckValueOrigin? KmPerLiterOrigin = null,
    decimal PerformanceTolerancePercent = 0,
    TimeOnly? LoadTime = null,
    int? Odometer = null,
    int? PreviousOdometer = null,
    decimal SplittingWindowHours = 0,
    DateOnly? OtherLoadDate = null,
    TimeOnly? OtherLoadTime = null,
    int RestrictedHoursStart = 0,
    int RestrictedHoursEnd = 0,
    bool FaceMatch = true,
    bool GpsOnStation = true,
    bool OdometerPhoto = true,
    decimal Amount = 0,
    decimal? RouteKm = null,
    decimal CapMarginPercent = 0,
    decimal DefaultDistanceKm = 0,
    string? TicketUuid = null,
    decimal? TicketAmount = null,
    int OtherTicketLoads = 0,
    decimal TicketAmountTolerancePercent = 0,
    int TicketDeadlineDays = 0,
    DateOnly? Today = null,
    decimal? PreviousReferencePrice = null);

public record ControlOutcome(
    LoadCheckResult Result,
    LoadCheckSeverity? Severity,
    string? Reason,
    string? Formula = null,
    IReadOnlyList<LoadCheckValue>? Values = null)
{
    public static ControlOutcome NotEvaluated(string reason) => new(LoadCheckResult.NotEvaluated, null, reason);
}

/// <summary>The load controls, pure and without a database. Control 3 is pure too: the evaluator feeds it the vehicle-day group.</summary>
public static class FuelControls
{
    public const string NoDriverReason = "La tarjeta no pertenece a ningún conductor.";
    public const string NoVehicleReason = "El conductor no tiene vehículo habitual.";
    public const string NoTankReason = "El vehículo no tiene capacidad de tanque.";
    public const string NoPreviousLoadReason = "Es la primera carga del vehículo, no hay carga anterior.";
    public const string NoPerformanceReason = "El vehículo no tiene rendimiento ni km por día para calcular los litros esperados.";
    public const string NoReferencePriceReason = "No hay precio de referencia para la estación ni para su zona.";
    public const string NoLoadVehicleReason = "La carga no tiene vehículo.";
    public const string NoOdometerReason = "La carga no tiene odómetro.";
    public const string FirstOdometerLoadReason = "Es la primera carga del vehículo con odómetro.";
    public const string NoCoherentOdometerReason = "No se puede calcular sin odómetro coherente.";
    public const string NoYieldReason = "El vehículo no tiene rendimiento.";
    public const string NoLoadMomentReason = "La carga no tiene fecha y hora.";
    public const string OdometerFormula = "odómetro − odómetro anterior > 0";
    public const string ActualYieldFormula = "km ÷ litros < rendimiento × (1 − tolerancia)";
    public const string SplittingFormula = "otra carga del vehículo a ≤ ventana de fraccionamiento";
    public const string ScheduleFormula = "la hora de la carga cae en el horario restringido";
    public const string IdentityFormula = "la selfie no coincide con la de referencia";
    public const string GpsFormula = "la ubicación no está dentro del radio de la estación";
    public const string OdometerPhotoFormula = "la foto del odómetro no se tomó con la cámara";
    public const string AmountCapFormula = "importe > mín(distancia ÷ rendimiento, tanque) × precio de referencia × (1 + margen)";
    public const string AmountCapValueName = "Monto tope";
    public const string NoTicketReason = "La carga no tiene ticket.";
    public const string NoTicketAmountReason = "El ticket no tiene monto.";
    public const string NoTodayReason = "No se conoce la fecha de hoy.";
    public const string TicketDuplicateFormula = "otra carga de la empresa con el mismo UUID del ticket";
    public const string TicketAmountFormula = "|monto del ticket − monto de la carga| ÷ monto de la carga > tolerancia";
    public const string TicketDeadlineFormula = "sin ticket después de la fecha de la carga + plazo de comprobación";
    public const decimal MinimumDaysForDistance = 0.25m;
    // Names of the values the estimated loss reads back from the saved checks.
    public const string LitersName = "Litros cargados";
    public const string TankName = "Capacidad del tanque";
    public const string TicketPriceName = "Precio del ticket";
    public const string DayLitersName = "Litros cargados del día";
    public const string LimitName = "Límite";

    public const string TankFormula = "litros > capacidad del tanque";
    public const string PriceFormula = "precio por litro > referencia × (1 + tolerancia)";
    public const string ExpectedConsumptionFormula = "litros del día > litros esperados × (1 + tolerancia)";

    public static ControlOutcome CheckIdentity(ControlInput input) =>
        FlagControl(input.FaceMatch, LoadCheckSeverity.Critical, IdentityFormula);

    public static ControlOutcome CheckGps(ControlInput input) =>
        FlagControl(input.GpsOnStation, LoadCheckSeverity.Critical, GpsFormula);

    public static ControlOutcome CheckOdometerPhoto(ControlInput input) =>
        FlagControl(input.OdometerPhoto, LoadCheckSeverity.Medium, OdometerPhotoFormula);

    /// <summary>
    /// Amount cap: expected liters = min(distance ÷ combined yield, tank) and cap = liters × reference price × (1 + margin).
    /// Distance is the larger of the route km of the load and days since the vehicle's previous authorized load (at least 0.25)
    /// × km per day, because the route is one day's and the fuel covers all of them; with neither, the company default distance. The cap is computed from the unrounded liters and rounded to 2 decimals, like the
    /// amount, and a load over the cap alerts; equal to the cap passes.
    /// </summary>
    public static ControlOutcome CheckAmountCap(ControlInput input)
    {
        if (input.VehicleId is null)
        {
            return ControlOutcome.NotEvaluated(NoLoadVehicleReason);
        }

        if (input.KmPerLiter is not { } kmPerLiter || kmPerLiter <= 0 || input.KmPerLiterOrigin is not { } yieldOrigin)
        {
            return ControlOutcome.NotEvaluated(NoYieldReason);
        }

        if (input.TankLiters is not { } tank || input.TankOrigin is not { } tankOrigin)
        {
            return ControlOutcome.NotEvaluated(NoTankReason);
        }

        if (input.ReferencePrice is not { } reference || input.ReferenceOrigin is not { } referenceOrigin)
        {
            return ControlOutcome.NotEvaluated(NoReferencePriceReason);
        }

        var values = new List<LoadCheckValue>();
        var distance = ExpectedDistance(input, values);
        var rawLiters = Math.Min(distance / kmPerLiter, tank);
        var liters = Math.Round(rawLiters, 2, MidpointRounding.AwayFromZero);
        var cap = Math.Round(rawLiters * reference * (1 + input.CapMarginPercent / 100m), 2, MidpointRounding.AwayFromZero);
        values.AddRange(
        [
            new("Rendimiento", kmPerLiter, "km/L", yieldOrigin),
            new("Capacidad del tanque", tank, "L", tankOrigin),
            new("Litros esperados", liters, "L", LoadCheckValueOrigin.Calculated),
            new("Precio de referencia", reference, "MXN/L", referenceOrigin),
            new("Margen", input.CapMarginPercent, "%", LoadCheckValueOrigin.ClientSettings),
            new(AmountCapValueName, cap, "MXN", LoadCheckValueOrigin.Calculated),
            new("Monto de la carga", input.Amount, "MXN", LoadCheckValueOrigin.Capture),
        ]);
        return input.Amount > cap
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null, AmountCapFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, AmountCapFormula, values);
    }

    /// <summary>Adds the "Distancia esperada" value (and the days and km per day behind it when they are used) and returns the distance.</summary>
    private static decimal ExpectedDistance(ControlInput input, List<LoadCheckValue> values)
    {
        if (input.LoadDate is { } loadDate && input.PreviousLoadDate is { } previousDate
            && input.KmPerDay is { } kmPerDay && input.KmPerDayOrigin is { } kmPerDayOrigin)
        {
            var days = Math.Max(loadDate.DayNumber - previousDate.DayNumber, MinimumDaysForDistance);
            var distance = Math.Round(days * kmPerDay, 2, MidpointRounding.AwayFromZero);
            if (input.RouteKm is not { } longerRoute || longerRoute <= distance)
            {
                values.Add(new("Días desde la carga anterior", days, "días", LoadCheckValueOrigin.Calculated));
                values.Add(new("Km por día", kmPerDay, "km/día", kmPerDayOrigin));
                values.Add(new("Distancia esperada", distance, "km", LoadCheckValueOrigin.Calculated));
                return distance;
            }
        }

        if (input.RouteKm is { } routeKm)
        {
            values.Add(new("Distancia esperada", routeKm, "km", LoadCheckValueOrigin.Capture));
            return routeKm;
        }

        values.Add(new("Distancia esperada", input.DefaultDistanceKm, "km", LoadCheckValueOrigin.ClientSettings));
        return input.DefaultDistanceKm;
    }

    /// <summary>
    /// Alert (critical) when another authorized load of the company has the same ticket UUID; the caller feeds how many
    /// other loads there are. Without a UUID there is nothing to compare.
    /// </summary>
    public static ControlOutcome CheckTicketDuplicate(ControlInput input)
    {
        if (string.IsNullOrEmpty(input.TicketUuid))
        {
            return ControlOutcome.NotEvaluated(NoTicketReason);
        }

        IReadOnlyList<LoadCheckValue> values =
        [
            new("Cargas con el mismo UUID", input.OtherTicketLoads + 1, "cargas", LoadCheckValueOrigin.Calculated),
        ];
        return input.OtherTicketLoads > 0
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null, TicketDuplicateFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, TicketDuplicateFormula, values);
    }

    /// <summary>
    /// Alert (medium) when the ticket amount differs from the load amount by more than the tolerance. The difference is
    /// |ticket − load| ÷ load, rounded to 2 decimals so what is shown is what was compared; exactly the tolerance passes.
    /// </summary>
    public static ControlOutcome CheckTicketAmount(ControlInput input)
    {
        if (string.IsNullOrEmpty(input.TicketUuid))
        {
            return ControlOutcome.NotEvaluated(NoTicketReason);
        }

        if (input.TicketAmount is not { } ticketAmount)
        {
            return ControlOutcome.NotEvaluated(NoTicketAmountReason);
        }

        var difference = Math.Round(Math.Abs(ticketAmount - input.Amount) / input.Amount * 100m, 2, MidpointRounding.AwayFromZero);
        IReadOnlyList<LoadCheckValue> values =
        [
            new("Monto del ticket", ticketAmount, "MXN", LoadCheckValueOrigin.Ticket),
            new("Monto de la carga", input.Amount, "MXN", LoadCheckValueOrigin.Capture),
            new("Diferencia", difference, "%", LoadCheckValueOrigin.Calculated),
            new("Tolerancia", input.TicketAmountTolerancePercent, "%", LoadCheckValueOrigin.ClientSettings),
        ];
        return difference > input.TicketAmountTolerancePercent
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, TicketAmountFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, TicketAmountFormula, values);
    }

    /// <summary>
    /// A load with a ticket passes. Without one it is pending until load date + deadline days (inclusive, Mexico City
    /// date in <see cref="ControlInput.Today"/>) and alerts (medium) the day after; the alert text lives in the formula
    /// because an alert row has no reason.
    /// </summary>
    public static ControlOutcome CheckTicketDeadline(ControlInput input)
    {
        var deadline = new LoadCheckValue("Plazo de comprobación", input.TicketDeadlineDays, "días", LoadCheckValueOrigin.ClientSettings);
        if (!string.IsNullOrEmpty(input.TicketUuid))
        {
            return new ControlOutcome(LoadCheckResult.Passed, null, null, TicketDeadlineFormula, [deadline]);
        }

        if (input.LoadDate is not { } loadDate || input.Today is not { } today)
        {
            return ControlOutcome.NotEvaluated(input.LoadDate is null ? NoLoadMomentReason : NoTodayReason);
        }

        var dueDate = loadDate.AddDays(input.TicketDeadlineDays);
        if (today <= dueDate)
        {
            return ControlOutcome.NotEvaluated($"Pendiente de comprobar. Vence el {dueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.");
        }

        return new ControlOutcome(
            LoadCheckResult.Alert,
            LoadCheckSeverity.Medium,
            null,
            $"Venció el plazo de comprobación ({input.TicketDeadlineDays} días)",
            [deadline, new("Días de atraso", today.DayNumber - dueDate.DayNumber, "días", LoadCheckValueOrigin.Calculated)]);
    }

    private static ControlOutcome FlagControl(bool passed, LoadCheckSeverity severity, string formula) =>
        passed
            ? new ControlOutcome(LoadCheckResult.Passed, null, null, formula)
            : new ControlOutcome(LoadCheckResult.Alert, severity, null, formula);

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
            new(LitersName, input.Liters, "L", LoadCheckValueOrigin.Calculated),
            new(TankName, tank, "L", tankOrigin),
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

        // A price can change during the day of the load and the load does not say which one it paid: the higher one
        // of the two is compared, so a legitimate charge is never an alert.
        reference = Math.Max(reference, input.PreviousReferencePrice ?? reference);

        // The tolerance is a percentage (5 means 5 %). The limit is rounded to the three decimals of the
        // ticket price so what is shown is exactly what was compared; equal to the limit is not an alert.
        var limit = Math.Round(reference * (1 + input.PriceTolerancePercent / 100m), 3, MidpointRounding.AwayFromZero);
        IReadOnlyList<LoadCheckValue> values =
        [
            new(TicketPriceName, input.PricePerLiter, "MXN/L", LoadCheckValueOrigin.Ticket),
            new("Precio de referencia", reference, "MXN/L", referenceOrigin),
            new("Tolerancia de precio", input.PriceTolerancePercent, "%", LoadCheckValueOrigin.ClientSettings),
            new(LimitName, limit, "MXN/L", LoadCheckValueOrigin.Calculated),
        ];
        return input.PricePerLiter > limit
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, PriceFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, PriceFormula, values);
    }

    /// <summary>
    /// Compares the liters of the whole vehicle-day (<see cref="ControlInput.GroupLiters"/>) with the liters expected since the
    /// previous load day: distance ÷ km per liter, where the distance is the larger of the route km of the day and
    /// days × km per day (the route is one day's, the fuel covers all of them). Expected and limit are rounded to the 2 decimals liters are
    /// shown with; equal to the limit is not an alert.
    /// </summary>
    public static ControlOutcome CheckExpectedConsumption(ControlInput input)
    {
        if (MissingData(input) is { } missing)
        {
            return missing;
        }

        if (input.LoadDate is not { } loadDate || input.PreviousLoadDate is not { } previousDate)
        {
            return ControlOutcome.NotEvaluated(NoPreviousLoadReason);
        }

        var days = loadDate.DayNumber - previousDate.DayNumber;
        if (ConsumptionDistance(input, days) is not var (distance, source)
            || input.KmPerLiter is not { } kmPerLiter || kmPerLiter <= 0 || input.KmPerLiterOrigin is not { } kmPerLiterOrigin)
        {
            return ControlOutcome.NotEvaluated(NoPerformanceReason);
        }

        var expected = Math.Round(distance / kmPerLiter, 2, MidpointRounding.AwayFromZero);
        var limit = Math.Round(expected * (1 + input.PerformanceTolerancePercent / 100m), 2, MidpointRounding.AwayFromZero);
        IReadOnlyList<LoadCheckValue> values =
        [
            new(DayLitersName, input.GroupLiters, "L", LoadCheckValueOrigin.Calculated),
            new("Días desde la carga anterior", days, "días", LoadCheckValueOrigin.Calculated),
            source,
            new("Rendimiento", kmPerLiter, "km/L", kmPerLiterOrigin),
            new("Litros esperados", expected, "L", LoadCheckValueOrigin.Calculated),
            new("Tolerancia de rendimiento", input.PerformanceTolerancePercent, "%", LoadCheckValueOrigin.ClientSettings),
            new(LimitName, limit, "L", LoadCheckValueOrigin.Calculated),
        ];
        return input.GroupLiters > limit
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, ExpectedConsumptionFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, ExpectedConsumptionFormula, values);
    }

    /// <summary>The consumption distance and the value it comes from; <c>null</c> when there is neither route km nor km per day.</summary>
    private static (decimal Distance, LoadCheckValue Source)? ConsumptionDistance(ControlInput input, int days)
    {
        var byDays = input.KmPerDay is { } kmPerDay && input.KmPerDayOrigin is { } origin
            ? (days * kmPerDay, new LoadCheckValue("Km por día", kmPerDay, "km/día", origin))
            : ((decimal Distance, LoadCheckValue Source)?)null;

        return input.RouteKm is { } routeKm && !(byDays?.Distance >= routeKm)
            ? (routeKm, new LoadCheckValue("Distancia de la ruta", routeKm, "km", LoadCheckValueOrigin.Capture))
            : byDays;
    }

    /// <summary>
    /// The odometer must go up between consecutive loads of the vehicle that have an odometer: km = odometer − previous
    /// odometer, and zero or negative km is an alert. The evaluator feeds the previous load with an odometer.
    /// </summary>
    public static ControlOutcome CheckOdometerConsistency(ControlInput input)
    {
        if (input.VehicleId is null)
        {
            return ControlOutcome.NotEvaluated(NoLoadVehicleReason);
        }

        if (input.Odometer is not { } odometer)
        {
            return ControlOutcome.NotEvaluated(NoOdometerReason);
        }

        if (input.PreviousOdometer is not { } previous)
        {
            return ControlOutcome.NotEvaluated(FirstOdometerLoadReason);
        }

        var km = odometer - previous;
        IReadOnlyList<LoadCheckValue> values =
        [
            new("Odómetro", odometer, "km", LoadCheckValueOrigin.Capture),
            new("Odómetro anterior", previous, "km", LoadCheckValueOrigin.PreviousLoad),
            new("Recorrido", km, "km", LoadCheckValueOrigin.Calculated),
        ];
        return km > 0
            ? new ControlOutcome(LoadCheckResult.Passed, null, null, OdometerFormula, values)
            : new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null, OdometerFormula, values);
    }

    /// <summary>
    /// Real yield (km ÷ liters, using the km of the odometer control) against the vehicle yield minus the yield tolerance.
    /// Real and minimum are rounded to 2 decimals so what is shown is what was compared; equal to the minimum passes.
    /// </summary>
    public static ControlOutcome CheckActualYield(ControlInput input)
    {
        if (input.VehicleId is null)
        {
            return ControlOutcome.NotEvaluated(NoLoadVehicleReason);
        }

        if (input.Odometer is not { } odometer || input.PreviousOdometer is not { } previous || odometer - previous <= 0 || input.Liters <= 0)
        {
            return ControlOutcome.NotEvaluated(NoCoherentOdometerReason);
        }

        if (input.KmPerLiter is not { } expected || expected <= 0 || input.KmPerLiterOrigin is not { } expectedOrigin)
        {
            return ControlOutcome.NotEvaluated(NoYieldReason);
        }

        var real = Math.Round((odometer - previous) / input.Liters, 2, MidpointRounding.AwayFromZero);
        var minimum = Math.Round(expected * (1 - input.PerformanceTolerancePercent / 100m), 2, MidpointRounding.AwayFromZero);
        IReadOnlyList<LoadCheckValue> values =
        [
            new("km/L reales", real, "km/L", LoadCheckValueOrigin.Calculated),
            new("km/L esperados", expected, "km/L", expectedOrigin),
            new("Tolerancia de rendimiento", input.PerformanceTolerancePercent, "%", LoadCheckValueOrigin.ClientSettings),
            new("Mínimo aceptado", minimum, "km/L", LoadCheckValueOrigin.Calculated),
        ];
        return real < minimum
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, ActualYieldFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, ActualYieldFormula, values);
    }

    /// <summary>
    /// Alert when another load of the same vehicle is within the splitting window (minutes between the two moments, in
    /// either direction; exactly the window is an alert). The evaluator feeds the closest other load, if any is in range.
    /// </summary>
    public static ControlOutcome CheckSplitting(ControlInput input)
    {
        if (input.VehicleId is null)
        {
            return ControlOutcome.NotEvaluated(NoLoadVehicleReason);
        }

        if (input.LoadDate is not { } date || input.LoadTime is not { } time)
        {
            return ControlOutcome.NotEvaluated(NoLoadMomentReason);
        }

        var windowMinutes = input.SplittingWindowHours * 60m;
        var window = new LoadCheckValue("Ventana de fraccionamiento", input.SplittingWindowHours, "h", LoadCheckValueOrigin.ClientSettings);
        if (input.OtherLoadDate is not { } otherDate || input.OtherLoadTime is not { } otherTime)
        {
            return new ControlOutcome(LoadCheckResult.Passed, null, null, SplittingFormula, [window]);
        }

        var minutes = MinutesBetween(date, time, otherDate, otherTime);
        if (minutes > windowMinutes)
        {
            return new ControlOutcome(LoadCheckResult.Passed, null, null, SplittingFormula, [window]);
        }

        IReadOnlyList<LoadCheckValue> values =
        [
            window,
            new("Diferencia con otra carga", minutes, "min", LoadCheckValueOrigin.OtherLoad),
        ];
        return new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Medium, null, SplittingFormula, values);
    }

    /// <summary>
    /// Alert (low severity) when the load hour falls in [start, end) of the restricted hours; the window crosses
    /// midnight when start is after end, and start equal to end means there is no restriction.
    /// </summary>
    public static ControlOutcome CheckSchedule(ControlInput input)
    {
        if (input.VehicleId is null)
        {
            return ControlOutcome.NotEvaluated(NoLoadVehicleReason);
        }

        if (input.LoadTime is not { } time)
        {
            return ControlOutcome.NotEvaluated(NoLoadMomentReason);
        }

        var start = input.RestrictedHoursStart;
        var end = input.RestrictedHoursEnd;
        var hour = time.Hour;
        var restricted = start != end && (start < end ? hour >= start && hour < end : hour >= start || hour < end);
        IReadOnlyList<LoadCheckValue> values =
        [
            new("Hora de la carga", hour, "h", LoadCheckValueOrigin.Capture),
            new("Inicio del horario restringido", start, "h", LoadCheckValueOrigin.ClientSettings),
            new("Fin del horario restringido", end, "h", LoadCheckValueOrigin.ClientSettings),
        ];
        return restricted
            ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Low, null, ScheduleFormula, values)
            : new ControlOutcome(LoadCheckResult.Passed, null, null, ScheduleFormula, values);
    }

    /// <summary>Absolute minutes between two load moments; seconds are ignored, as loads are captured to the minute.</summary>
    public static int MinutesBetween(DateOnly date, TimeOnly time, DateOnly otherDate, TimeOnly otherTime) =>
        Math.Abs(((date.DayNumber - otherDate.DayNumber) * 1440) + ((time.Hour - otherTime.Hour) * 60) + (time.Minute - otherTime.Minute));

    public static ControlOutcome Check(LoadControl control, ControlInput input) => control switch
    {
        LoadControl.Identity => CheckIdentity(input),
        LoadControl.Gps => CheckGps(input),
        LoadControl.OdometerPhoto => CheckOdometerPhoto(input),
        LoadControl.AmountCap => CheckAmountCap(input),
        LoadControl.TankCapacity => CheckTankCapacity(input),
        LoadControl.FuelPrice => CheckFuelPrice(input),
        LoadControl.ExpectedConsumption => CheckExpectedConsumption(input),
        LoadControl.OdometerConsistency => CheckOdometerConsistency(input),
        LoadControl.ActualYield => CheckActualYield(input),
        LoadControl.Splitting => CheckSplitting(input),
        LoadControl.Schedule => CheckSchedule(input),
        LoadControl.TicketDuplicate => CheckTicketDuplicate(input),
        LoadControl.TicketAmount => CheckTicketAmount(input),
        LoadControl.TicketDeadline => CheckTicketDeadline(input),
        _ => throw new ArgumentOutOfRangeException(nameof(control)),
    };

    private static ControlOutcome? MissingData(ControlInput input) =>
        input.DriverId is null ? ControlOutcome.NotEvaluated(NoDriverReason)
        : input.VehicleId is null ? ControlOutcome.NotEvaluated(NoVehicleReason)
        : null;
}