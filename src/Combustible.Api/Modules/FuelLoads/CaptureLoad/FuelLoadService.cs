using System.Globalization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads.ExpectedConsumption;
using Combustible.Api.Modules.FuelLoads.ListLoads;
using Combustible.Api.Modules.FuelLoads.SequenceControls;
using Combustible.Api.Modules.FuelLoads.TicketControls;
using Combustible.Api.Modules.StationsAndPrices.Lookup;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.CaptureLoad;

public class FuelLoadService(
    AppDbContext db,
    DriverLookup driverLookup,
    VehicleSpecsService vehicleSpecs,
    PriceLookup priceLookup,
    CompanySettingsService companySettings,
    ExpectedConsumptionEvaluator expectedConsumption,
    VehicleSequenceEvaluator vehicleSequence,
    TicketControlsEvaluator ticketControls,
    FuelLoadListService loadList,
    ICurrentUser currentUser,
    AuditLogService auditLog,
    TimeProvider timeProvider)
{
    private const int MaxCardNumberLength = 50;
    private const int MaxReleaseReasonLength = 140;
    private const decimal MaxAmount = 9_999_999_999.99m;
    private const decimal MaxPricePerLiter = 999_999.999m;
    private const decimal MaxLiters = 9_999_999.99m;
    private const int MaxOdometer = 9_999_999;
    private const decimal MaxRouteKm = 99_999.99m;

    public Task<Outcome<FuelLoadResponse>> CaptureAsync(
        CaptureFuelLoadRequest request,
        Guid companyId,
        CancellationToken cancellationToken) =>
        RunAsync(request, companyId, persist: true, cancellationToken);

    /// <summary>
    /// Runs the exact capture pipeline (validation, links, controls) inside a transaction that is
    /// rolled back, so the result cannot diverge from a real capture and nothing is saved.
    /// </summary>
    public Task<Outcome<FuelLoadResponse>> PreviewAsync(
        CaptureFuelLoadRequest request,
        Guid companyId,
        CancellationToken cancellationToken) =>
        RunAsync(request, companyId, persist: false, cancellationToken);

    private async Task<Outcome<FuelLoadResponse>> RunAsync(
        CaptureFuelLoadRequest request,
        Guid companyId,
        bool persist,
        CancellationToken cancellationToken)
    {
        var errors = new Errors();
        var valid = Validate(request, errors);
        if (valid is null)
        {
            return Outcome<FuelLoadResponse>.Invalid(errors.ToDictionary());
        }

        var stationName = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == valid.StationId)
            .Select(s => s.Name)
            .SingleOrDefaultAsync(cancellationToken);
        if (stationName is null)
        {
            return Outcome<FuelLoadResponse>.Invalid(new Dictionary<string, string[]>
            {
                ["fuelStationId"] = ["La estación no existe."],
            });
        }

        // The driver and the usual vehicle are snapshotted now so later card or assignment
        // changes never rewrite the load. An unknown card saves the load without them; a vehicle
        // must exist and be active, and its usual driver (if any) is the driver of the load.
        DriverResolution resolution;
        if (valid.VehicleId is { } requestedVehicleId)
        {
            resolution = await driverLookup.ResolveByVehicleAsync(requestedVehicleId, cancellationToken);
            var vehicleError = resolution.Status switch
            {
                DriverResolutionStatus.VehicleNotFound => "El vehículo no existe.",
                DriverResolutionStatus.VehicleInactive => "El vehículo está dado de baja.",
                _ => null,
            };
            if (vehicleError is not null)
            {
                return Outcome<FuelLoadResponse>.Invalid(new Dictionary<string, string[]> { ["vehicleId"] = [vehicleError] });
            }
        }
        else
        {
            resolution = await driverLookup.ResolveByCardAsync(companyId, valid.CardNumber!, cancellationToken);
        }

        // The lock comes before reading the previous loads, so a concurrent capture is either already committed or waits.
        // A preview saves nothing, so it does not queue behind the captures.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (persist && !await CompanyLoadLock.TryAcquireAsync(db, companyId, cancellationToken))
        {
            return Outcome<FuelLoadResponse>.Conflict(CompanyLoadLock.BusyMessage);
        }

        var load = new FuelLoad
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CardNumber = valid.CardNumber,
            DriverId = resolution.DriverId,
            VehicleId = resolution.VehicleId,
            FuelStationId = valid.StationId,
            LoadDate = valid.LoadDate,
            LoadTime = valid.LoadTime,
            Amount = valid.Amount,
            PricePerLiter = valid.PricePerLiter,
            Liters = valid.Liters,
            Odometer = valid.Odometer,
            RouteKm = valid.RouteKm,
            TicketUuid = valid.TicketUuid,
            TicketAmount = valid.TicketAmount,
            FaceMatch = valid.FaceMatch,
            GpsOnStation = valid.GpsOnStation,
            OdometerPhoto = valid.OdometerPhoto,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };
        var settings = await companySettings.GetAsync(companyId, cancellationToken);
        load.Snapshot = await SnapshotAsync(load.VehicleId, settings, cancellationToken);
        db.Add(load);

        var input = await BuildInputAsync(load, settings, cancellationToken);

        // Pre-authorization first: a blocking alert leaves the load unauthorized and it is not reconciled.
        var preOutcomes = LoadCheckRules.PreAuthorizationControls.ToDictionary(control => control, control => FuelControls.Check(control, input));
        load.Authorization = LoadCheckRules.Authorize(preOutcomes, settings);
        var authorized = load.Authorization == LoadAuthorization.Authorized;
        var checks = preOutcomes.Select(o => NewCheck(load, o.Key, o.Value)).ToList();
        checks.AddRange(LoadCheckRules.ReconciliationControls
            .Where(control => !authorized || control is LoadControl.TankCapacity or LoadControl.FuelPrice || LoadCheckRules.TicketControls.Contains(control))
            .Select(control => NewCheck(
                load,
                control,
                authorized ? FuelControls.Check(control, input) : ControlOutcome.NotEvaluated(LoadCheckRules.UnauthorizedReason))));
        db.AddRange(checks);

        // Control 3 groups by vehicle and day, so saving this load can change the result of other loads: the
        // group of this day and the next group (whose previous load day may have moved). The odometer, yield and
        // splitting controls also depend on the neighbours: this load, the next one and the ones inside the splitting
        // window are re-evaluated. An unauthorized load is outside every sequence, so nothing is re-evaluated for it.
        // Everything commits together. A preview runs the same steps and rolls the transaction back.
        await db.SaveChangesAsync(cancellationToken);
        if (authorized && load.TicketUuid is not null)
        {
            // A repeated ticket flags the older loads that carry the same UUID too.
            await ticketControls.ReevaluateDuplicatesAsync(load.TicketUuid, cancellationToken);
        }

        if (authorized && load.VehicleId is { } loadVehicleId)
        {
            await expectedConsumption.ReevaluateAroundAsync(loadVehicleId, load.LoadDate, cancellationToken);
            await vehicleSequence.ReevaluateAroundAsync(
                loadVehicleId,
                new LoadPosition(load.LoadDate, load.LoadTime, load.CreatedAt, load.Id),
                cancellationToken);
        }
        else if (authorized)
        {
            db.AddRange(NotEvaluatedChecks(load, input));
        }

        await db.SaveChangesAsync(cancellationToken);
        var savedChecks = await db.Set<LoadCheck>().AsNoTracking().Where(c => c.FuelLoadId == load.Id).ToListAsync(cancellationToken);
        var alertIds = await AlertChecks.Listed(db).Where(c => c.FuelLoadId == load.Id).Select(c => c.Id).ToHashSetAsync(cancellationToken);
        var response = ToResponse(load, stationName, resolution, savedChecks, alertIds);

        if (persist)
        {
            await transaction.CommitAsync(cancellationToken);
            return Outcome<FuelLoadResponse>.Created(response);
        }

        await transaction.RollbackAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Outcome<FuelLoadResponse>.Ok(response);
    }

    /// <summary>
    /// Moves a load to another vehicle: its checks are evaluated as if it had been captured with that vehicle (with the
    /// current settings), and the loads that depend on it are re-evaluated on both vehicles. The pre-authorization checks
    /// of other loads are not touched.
    /// </summary>
    public async Task<Outcome<FuelLoadResponse>> CorrectVehicleAsync(
        Guid loadId,
        CorrectVehicleRequest request,
        CancellationToken cancellationToken)
    {
        if (request.VehicleId is not { } newVehicleId)
        {
            return InvalidVehicle("El vehículo es obligatorio.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company query filter hides the loads of other companies, so they are a 404.
        var load = await db.Set<FuelLoad>().SingleOrDefaultAsync(l => l.Id == loadId, cancellationToken);
        if (load is null)
        {
            return Outcome<FuelLoadResponse>.NotFound($"No existe la carga '{loadId}'.");
        }

        if (!await CompanyLoadLock.TryAcquireAsync(db, load.CompanyId, cancellationToken))
        {
            return Outcome<FuelLoadResponse>.Conflict(CompanyLoadLock.BusyMessage);
        }

        await db.Entry(load).ReloadAsync(cancellationToken);
        var resolution = await driverLookup.ResolveByVehicleAsync(newVehicleId, cancellationToken);
        if (resolution.Status == DriverResolutionStatus.VehicleNotFound)
        {
            return Outcome<FuelLoadResponse>.NotFound("El vehículo no existe.");
        }

        if (resolution.Status == DriverResolutionStatus.VehicleInactive)
        {
            return InvalidVehicle("El vehículo está dado de baja.");
        }

        var oldVehicleId = load.VehicleId;
        if (oldVehicleId == newVehicleId)
        {
            return InvalidVehicle("La carga ya es de ese vehículo.");
        }

        if (load.VehicleCorrectedAt is null)
        {
            load.OriginalVehicleId = oldVehicleId;
        }

        load.VehicleId = newVehicleId;
        load.VehicleCorrectedAt = timeProvider.GetUtcNow();
        load.VehicleCorrectedBy = currentUser.Name;

        // A card identifies its driver whatever the vehicle; a load captured by vehicle takes the driver of the new one.
        if (load.CardNumber is null)
        {
            load.DriverId = resolution.DriverId;
        }

        // The new vehicle brings its own data; the parameters stay the ones of the capture.
        var settings = load.Snapshot?.Settings ?? await companySettings.GetAsync(load.CompanyId, cancellationToken);
        load.Snapshot = await SnapshotAsync(load.VehicleId, settings, cancellationToken);
        var input = await BuildInputAsync(load, settings, cancellationToken);
        var preOutcomes = LoadCheckRules.PreAuthorizationControls.ToDictionary(control => control, control => FuelControls.Check(control, input));
        // A load released by hand stays authorized whatever the new vehicle says.
        load.Authorization = load.ReleasedAt is null ? LoadCheckRules.Authorize(preOutcomes, settings) : LoadAuthorization.Authorized;

        var outcomes = new Dictionary<LoadControl, ControlOutcome>(preOutcomes);
        foreach (var (control, outcome) in ReconciliationOutcomes(load, input))
        {
            outcomes[control] = outcome;
        }

        await ApplyOutcomesAsync(load, outcomes, cancellationToken);

        var oldPlate = oldVehicleId is { } previousId
            ? await db.Set<Vehicle>().AsNoTracking().Where(v => v.Id == previousId).Select(v => v.Plate).FirstOrDefaultAsync(cancellationToken)
            : null;
        auditLog.Record(
            load.CompanyId,
            AuditAction.Corrected,
            nameof(FuelLoad),
            load.Id,
            "Corrigió el vehículo de la carga",
            new { VehicleId = oldVehicleId, VehiclePlate = oldPlate },
            new { VehicleId = newVehicleId, VehiclePlate = resolution.VehiclePlate });
        await db.SaveChangesAsync(cancellationToken);
        await ReevaluateDependentsAsync(load, new[] { oldVehicleId, newVehicleId }.OfType<Guid>(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Outcome<FuelLoadResponse>.Ok((await loadList.GetAsync(loadId, cancellationToken))!);
    }

    /// <summary>
    /// Authorizes by hand a load that a blocking control left unauthorized: it is reconciled and enters the sequence of
    /// its vehicle. The pre-authorization checks are kept as they were, so their alerts can be reviewed.
    /// </summary>
    public async Task<Outcome<FuelLoadResponse>> ReleaseAsync(
        Guid loadId,
        ReleaseLoadRequest request,
        CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            return InvalidRelease("El motivo es obligatorio.");
        }

        if (reason.Length > MaxReleaseReasonLength)
        {
            return InvalidRelease($"El motivo no puede exceder {MaxReleaseReasonLength} caracteres.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company query filter hides the loads of other companies, so they are a 404.
        var load = await db.Set<FuelLoad>().SingleOrDefaultAsync(l => l.Id == loadId, cancellationToken);
        if (load is null)
        {
            return Outcome<FuelLoadResponse>.NotFound($"No existe la carga '{loadId}'.");
        }

        if (!await CompanyLoadLock.TryAcquireAsync(db, load.CompanyId, cancellationToken))
        {
            return Outcome<FuelLoadResponse>.Conflict(CompanyLoadLock.BusyMessage);
        }

        await db.Entry(load).ReloadAsync(cancellationToken);
        if (load.Authorization == LoadAuthorization.Authorized)
        {
            return InvalidRelease("La carga ya está autorizada.");
        }

        load.Authorization = LoadAuthorization.Authorized;
        load.ReleasedAt = timeProvider.GetUtcNow();
        load.ReleasedBy = currentUser.Name;
        load.ReleaseReason = reason;

        load.Snapshot ??= await SnapshotAsync(
            load.VehicleId,
            await companySettings.GetAsync(load.CompanyId, cancellationToken),
            cancellationToken);
        var input = await BuildInputAsync(load, load.Snapshot.Settings, cancellationToken);
        await ApplyOutcomesAsync(load, ReconciliationOutcomes(load, input), cancellationToken);
        auditLog.Record(
            load.CompanyId,
            AuditAction.Released,
            nameof(FuelLoad),
            load.Id,
            "Liberó una carga no autorizada",
            new { Authorization = nameof(LoadAuthorization.Unauthorized) },
            new { Authorization = nameof(LoadAuthorization.Authorized), ReleaseReason = reason });
        await db.SaveChangesAsync(cancellationToken);

        await ReevaluateDependentsAsync(load, new[] { load.VehicleId }.OfType<Guid>(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Outcome<FuelLoadResponse>.Ok((await loadList.GetAsync(loadId, cancellationToken))!);
    }

    private static Outcome<FuelLoadResponse> InvalidRelease(string message) =>
        Outcome<FuelLoadResponse>.Invalid(new Dictionary<string, string[]> { ["reason"] = [message] });

    /// <summary>
    /// The reconciliation results that do not depend on the neighbours of the load; the sequence evaluators write the
    /// rest. A load without vehicle has no sequence, so all of them are evaluated here.
    /// </summary>
    private static Dictionary<LoadControl, ControlOutcome> ReconciliationOutcomes(FuelLoad load, ControlInput input)
    {
        if (load.Authorization != LoadAuthorization.Authorized)
        {
            return LoadCheckRules.ReconciliationControls.ToDictionary(c => c, _ => ControlOutcome.NotEvaluated(LoadCheckRules.UnauthorizedReason));
        }

        return LoadCheckRules.ReconciliationControls
            .Where(c => load.VehicleId is null || c is LoadControl.TankCapacity or LoadControl.FuelPrice || LoadCheckRules.TicketControls.Contains(c))
            .ToDictionary(c => c, c => FuelControls.Check(c, input));
    }

    private async Task ApplyOutcomesAsync(
        FuelLoad load,
        Dictionary<LoadControl, ControlOutcome> outcomes,
        CancellationToken cancellationToken)
    {
        var existing = await db.Set<LoadCheck>()
            .Where(c => c.FuelLoadId == load.Id)
            .ToDictionaryAsync(c => c.Control, cancellationToken);
        foreach (var (control, outcome) in outcomes)
        {
            if (existing.TryGetValue(control, out var check))
            {
                check.Apply(outcome);
            }
            else
            {
                db.Add(NewCheck(load, control, outcome));
            }
        }
    }

    /// <summary>Re-evaluates the loads that depend on this one; it must already be saved.</summary>
    private async Task ReevaluateDependentsAsync(FuelLoad load, IEnumerable<Guid> vehicleIds, CancellationToken cancellationToken)
    {
        if (load.TicketUuid is not null)
        {
            await ticketControls.ReevaluateDuplicatesAsync(load.TicketUuid, cancellationToken);
        }

        var position = new LoadPosition(load.LoadDate, load.LoadTime, load.CreatedAt, load.Id);
        foreach (var vehicleId in vehicleIds)
        {
            await expectedConsumption.ReevaluateAroundAsync(vehicleId, load.LoadDate, cancellationToken);
            await vehicleSequence.ReevaluateAroundAsync(vehicleId, position, cancellationToken);
        }
    }

    private static Outcome<FuelLoadResponse> InvalidVehicle(string message) =>
        Outcome<FuelLoadResponse>.Invalid(new Dictionary<string, string[]> { ["vehicleId"] = [message] });

    private async Task<LoadSnapshot> SnapshotAsync(Guid? vehicleId, CompanySettings settings, CancellationToken cancellationToken)
    {
        var specs = vehicleId is { } id ? await vehicleSpecs.GetAsync(id, cancellationToken) : null;
        if (specs is { KmPerDaySource: VehicleKmPerDaySource.CompanyDefault })
        {
            specs = specs with { KmPerDay = settings.DefaultKmPerDay };
        }

        return new LoadSnapshot(settings, specs);
    }

    private async Task<ControlInput> BuildInputAsync(FuelLoad load, CompanySettings settings, CancellationToken cancellationToken)
    {
        // The effective tank (catalog or adjusted) is read through Fleet's public service and saved as
        // values on the check, so changing the tank later never rewrites earlier loads.
        var specs = load.Snapshot!.Vehicle;
        var reference = specs is null
            ? null
            : await priceLookup.GetReferenceAsync(load.FuelStationId, specs.FuelTypeId, load.LoadDate, cancellationToken);
        var previousLoadDate = load.VehicleId is { } previousVehicleId
            ? await vehicleSequence.PreviousLoadDateAsync(
                previousVehicleId,
                new LoadPosition(load.LoadDate, load.LoadTime, load.CreatedAt, load.Id),
                cancellationToken)
            : null;
        var otherTicketLoads = load.TicketUuid is null
            ? 0
            : await ticketControls.CountOtherLoadsAsync(load.TicketUuid, load.Id, cancellationToken);
        return new ControlInput(
            load.DriverId,
            load.VehicleId,
            load.Liters,
            specs?.TankLiters,
            specs is null ? null : OriginOf(specs.TankSource),
            load.PricePerLiter,
            reference?.Price,
            reference is null ? null : OriginOf(reference.Origin),
            settings.PriceTolerancePercent,
            LoadDate: load.LoadDate,
            PreviousLoadDate: previousLoadDate,
            KmPerDay: specs?.KmPerDay,
            KmPerDayOrigin: specs is null ? null : OriginOf(specs.KmPerDaySource),
            KmPerLiter: specs?.CombinedKmPerLiter,
            KmPerLiterOrigin: specs is null ? null : OriginOf(specs.PerformanceSource),
            FaceMatch: load.FaceMatch,
            GpsOnStation: load.GpsOnStation,
            OdometerPhoto: load.OdometerPhoto,
            Amount: load.Amount,
            RouteKm: load.RouteKm,
            CapMarginPercent: settings.CapMarginPercent,
            DefaultDistanceKm: settings.DefaultDistanceKm,
            TicketUuid: load.TicketUuid,
            TicketAmount: load.TicketAmount,
            OtherTicketLoads: otherTicketLoads,
            TicketAmountTolerancePercent: settings.TicketAmountTolerancePercent,
            TicketDeadlineDays: settings.TicketDeadlineDays,
            Today: MexicoTime.Today(timeProvider),
            PreviousReferencePrice: reference?.PreviousPrice);
    }

    private static FuelLoadResponse ToResponse(
        FuelLoad load,
        string stationName,
        DriverResolution resolution,
        IReadOnlyList<LoadCheck> checks,
        IReadOnlySet<Guid> alertIds) => new(
        load.Id,
        load.CardNumber,
        load.FuelStationId,
        stationName,
        load.LoadDate,
        load.LoadTime,
        load.Amount,
        load.PricePerLiter,
        load.Liters,
        load.Odometer,
        load.RouteKm,
        load.TicketUuid,
        load.TicketAmount,
        load.TicketUuid is not null,
        load.FaceMatch,
        load.GpsOnStation,
        load.OdometerPhoto,
        load.Authorization,
        load.DriverId,
        resolution.DriverName,
        load.VehicleId,
        resolution.VehiclePlate,
        FuelLoadLinkRules.Of(load.DriverId, load.VehicleId),
        LoadCheckRules.Evaluation(checks.Select(c => c.Result)),
        LoadCheckRules.AmountCapOf(checks),
        checks.Count(c => c.Result == LoadCheckResult.Alert),
        LoadCheckRules.ToResponses(checks, alertIds),
        load.VehicleCorrected,
        load.ReleasedAt,
        load.ReleasedBy,
        load.ReleaseReason);

    /// <summary>Validates the body and normalizes it; returns <c>null</c> (with the errors filled in) when it is invalid.</summary>
    private ValidLoad? Validate(CaptureFuelLoadRequest request, Errors errors)
    {
        var cardNumber = request.CardNumber?.Trim() ?? string.Empty;
        if (cardNumber.Length > MaxCardNumberLength)
        {
            errors.Add("cardNumber", $"La tarjeta no puede exceder {MaxCardNumberLength} caracteres.");
        }

        if ((cardNumber.Length > 0) == (request.VehicleId is not null))
        {
            errors.Add("vehicleId", "Indica el vehículo o la tarjeta, no ambos.");
        }

        if (request.FuelStationId is null)
        {
            errors.Add("fuelStationId", "La estación es obligatoria.");
        }

        ValidateMoment(request, errors);

        var pricePerLiter = request.PricePerLiter is { } rawPrice
            ? RoundPrice(rawPrice)
            : (decimal?)null;
        if (pricePerLiter is null)
        {
            errors.Add("pricePerLiter", "El precio por litro es obligatorio.");
        }
        else if (pricePerLiter <= 0)
        {
            errors.Add("pricePerLiter", "El precio por litro debe ser mayor que cero.");
        }
        else if (pricePerLiter > MaxPricePerLiter)
        {
            errors.Add("pricePerLiter", $"El precio por litro no puede exceder {MaxPricePerLiter.ToString("N3", CultureInfo.InvariantCulture)}.");
        }

        var (liters, amount) = ValidateQuantity(request, pricePerLiter, errors);
        var odometer = ValidateOdometer(request.Odometer, errors);
        var routeKm = ValidateRouteKm(request.RouteKm, errors);
        var (ticketUuid, ticketAmount) = TicketValidation.Validate(request.TicketUuid, request.TicketAmount, amount, errors.Add);

        if (errors.Any)
        {
            return null;
        }

        return new ValidLoad(
            cardNumber.Length == 0 ? null : cardNumber,
            request.VehicleId,
            request.FuelStationId!.Value,
            request.LoadDate!.Value,
            request.LoadTime!.Value,
            liters!.Value,
            amount!.Value,
            pricePerLiter!.Value,
            odometer!.Value,
            routeKm,
            ticketUuid,
            ticketAmount,
            request.FaceMatch ?? true,
            request.GpsOnStation ?? true,
            request.OdometerPhoto ?? true);
    }

    private void ValidateMoment(CaptureFuelLoadRequest request, Errors errors)
    {
        var nowLocal = MexicoTime.ToLocal(timeProvider.GetUtcNow());
        var today = DateOnly.FromDateTime(nowLocal);
        if (request.LoadDate is null)
        {
            errors.Add("loadDate", "La fecha es obligatoria.");
        }
        else if (request.LoadDate > today)
        {
            errors.Add("loadDate", "La fecha no puede ser futura.");
        }

        if (request.LoadTime is null)
        {
            errors.Add("loadTime", "La hora es obligatoria.");
        }
        else if (request.LoadDate == today && request.LoadTime > TimeOnly.FromDateTime(nowLocal))
        {
            errors.Add("loadTime", "La hora no puede ser futura.");
        }
    }

    /// <summary>Exactly one of liters/amount is captured; the other is derived with the price per liter.</summary>
    private static (decimal? Liters, decimal? Amount) ValidateQuantity(
        CaptureFuelLoadRequest request,
        decimal? pricePerLiter,
        Errors errors)
    {
        if ((request.Liters is not null) == (request.Amount is not null))
        {
            errors.Add("liters", "Indica los litros o el importe, no ambos.");
            return (null, null);
        }

        if (request.Liters is { } rawLiters)
        {
            var liters = RoundLiters(rawLiters);
            if (liters <= 0)
            {
                errors.Add("liters", "Los litros deben ser mayores que cero.");
            }
            else if (liters > MaxLiters)
            {
                errors.Add("liters", $"Los litros no pueden exceder {MaxLiters.ToString("N2", CultureInfo.InvariantCulture)}.");
            }
            else if (pricePerLiter is > 0 and <= MaxPricePerLiter)
            {
                var derived = AmountOfLiters(liters, pricePerLiter.Value);
                if (derived > MaxAmount)
                {
                    errors.Add("liters", $"El importe resultante no puede exceder {MaxAmount.ToString("N2", CultureInfo.InvariantCulture)}.");
                }
                else
                {
                    return (liters, derived);
                }
            }

            return (null, null);
        }

        var amount = RoundAmount(request.Amount!.Value);
        if (amount <= 0)
        {
            errors.Add("amount", "El importe debe ser mayor que cero.");
        }
        else if (amount > MaxAmount)
        {
            errors.Add("amount", $"El importe no puede exceder {MaxAmount.ToString("N2", CultureInfo.InvariantCulture)}.");
        }
        else if (pricePerLiter is > 0 and <= MaxPricePerLiter)
        {
            var derived = Math.Round(amount / pricePerLiter.Value, 2, MidpointRounding.AwayFromZero);
            if (derived <= 0)
            {
                errors.Add("amount", "El importe es demasiado pequeño para el precio por litro indicado.");
            }
            else if (derived > MaxLiters)
            {
                errors.Add("amount", $"Los litros resultantes no pueden exceder {MaxLiters.ToString("N2", CultureInfo.InvariantCulture)}.");
            }
            else
            {
                return (derived, amount);
            }
        }

        return (null, null);
    }

    /// <summary>
    /// The amount the capture would store for a body: the captured amount, or liters times price per liter, rounded the same way.
    /// <c>null</c> when the body does not give it (neither or both of liters/amount, or no price), which the capture rejects.
    /// </summary>
    public static decimal? AmountOf(decimal? liters, decimal? amount, decimal? pricePerLiter)
    {
        if ((liters is not null) == (amount is not null))
        {
            return null;
        }

        if (amount is { } captured)
        {
            return RoundAmount(captured);
        }

        return pricePerLiter is { } price
            ? AmountOfLiters(RoundLiters(liters!.Value), RoundPrice(price))
            : null;
    }

    private static decimal RoundPrice(decimal pricePerLiter) => Math.Round(pricePerLiter, 3, MidpointRounding.AwayFromZero);

    private static decimal RoundAmount(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static decimal RoundLiters(decimal liters) => Math.Round(liters, 2, MidpointRounding.AwayFromZero);

    private static decimal AmountOfLiters(decimal roundedLiters, decimal roundedPricePerLiter) =>
        RoundAmount(roundedLiters * roundedPricePerLiter);

    private static int? ValidateOdometer(int? odometer, Errors errors)
    {
        if (odometer is null)
        {
            errors.Add("odometer", "El odómetro es obligatorio.");
        }
        else if (odometer <= 0)
        {
            errors.Add("odometer", "El odómetro debe ser mayor que cero.");
        }
        else if (odometer > MaxOdometer)
        {
            errors.Add("odometer", $"El odómetro no puede exceder {MaxOdometer.ToString("N0", CultureInfo.InvariantCulture)} km.");
        }

        return odometer is > 0 and <= MaxOdometer ? odometer : null;
    }

    private static decimal? ValidateRouteKm(decimal? rawRouteKm, Errors errors)
    {
        if (rawRouteKm is null)
        {
            return null;
        }

        var routeKm = Math.Round(rawRouteKm.Value, 2, MidpointRounding.AwayFromZero);
        if (routeKm <= 0)
        {
            errors.Add("routeKm", "Los km de la ruta deben ser mayores que cero.");
        }
        else if (routeKm > MaxRouteKm)
        {
            errors.Add("routeKm", $"Los km de la ruta no pueden exceder {MaxRouteKm.ToString("N2", CultureInfo.InvariantCulture)}.");
        }

        return routeKm;
    }

    private sealed record ValidLoad(
        string? CardNumber,
        Guid? VehicleId,
        Guid StationId,
        DateOnly LoadDate,
        TimeOnly LoadTime,
        decimal Liters,
        decimal Amount,
        decimal PricePerLiter,
        int Odometer,
        decimal? RouteKm,
        string? TicketUuid,
        decimal? TicketAmount,
        bool FaceMatch,
        bool GpsOnStation,
        bool OdometerPhoto);

    /// <summary>A load without vehicle has no sequence: every control that is not evaluated at capture is NotEvaluated.</summary>
    private static List<LoadCheck> NotEvaluatedChecks(FuelLoad load, ControlInput input) =>
        LoadCheckRules.ReconciliationControls
            .Where(control => control is not (LoadControl.TankCapacity or LoadControl.FuelPrice) && !LoadCheckRules.TicketControls.Contains(control))
            .Select(control => NewCheck(load, control, FuelControls.Check(control, input)))
            .ToList();

    private static LoadCheck NewCheck(FuelLoad load, LoadControl control, ControlOutcome outcome) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = load.CompanyId,
        FuelLoadId = load.Id,
        Control = control,
        Result = outcome.Result,
        Severity = outcome.Severity,
        Reason = outcome.Reason,
        Formula = outcome.Formula,
        Values = outcome.Values,
        CreatedAt = load.CreatedAt,
    };

    private static LoadCheckValueOrigin OriginOf(VehicleValueSource source) => source switch
    {
        VehicleValueSource.Catalog => LoadCheckValueOrigin.Catalog,
        VehicleValueSource.Adjusted => LoadCheckValueOrigin.Adjusted,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static LoadCheckValueOrigin OriginOf(VehicleKmPerDaySource source) => source switch
    {
        VehicleKmPerDaySource.Vehicle => LoadCheckValueOrigin.Vehicle,
        VehicleKmPerDaySource.CompanyDefault => LoadCheckValueOrigin.CompanyDefault,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    private static LoadCheckValueOrigin OriginOf(PriceReferenceOrigin origin) => origin switch
    {
        PriceReferenceOrigin.Station => LoadCheckValueOrigin.Station,
        PriceReferenceOrigin.Zone => LoadCheckValueOrigin.Zone,
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    private sealed class Errors
    {
        private readonly Dictionary<string, List<string>> items = [];

        public bool Any => items.Count > 0;

        public void Add(string field, string message)
        {
            if (!items.TryGetValue(field, out var list))
            {
                items[field] = list = [];
            }

            list.Add(message);
        }

        public IReadOnlyDictionary<string, string[]> ToDictionary() =>
            items.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }
}