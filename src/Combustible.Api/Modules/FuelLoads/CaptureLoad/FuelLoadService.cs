using System.Globalization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads.ExpectedConsumption;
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
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private const int MaxCardNumberLength = 50;
    private const decimal MaxAmount = 9_999_999_999.99m;
    private const decimal MaxPricePerLiter = 999_999.999m;
    private const decimal MaxLiters = 9_999_999.99m;

    public async Task<Outcome<FuelLoadResponse>> CaptureAsync(
        CaptureFuelLoadRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = new Errors();
        var cardNumber = request.CardNumber?.Trim() ?? string.Empty;
        if (cardNumber.Length == 0)
        {
            errors.Add("cardNumber", "La tarjeta es obligatoria.");
        }
        else if (cardNumber.Length > MaxCardNumberLength)
        {
            errors.Add("cardNumber", $"La tarjeta no puede exceder {MaxCardNumberLength} caracteres.");
        }

        var stationId = request.FuelStationId;
        if (stationId is null)
        {
            errors.Add("fuelStationId", "La estación es obligatoria.");
        }

        var loadDate = request.LoadDate;
        var today = DateOnly.FromDateTime(MexicoTime.ToLocal(timeProvider.GetUtcNow()));
        if (loadDate is null)
        {
            errors.Add("loadDate", "La fecha es obligatoria.");
        }
        else if (loadDate > today)
        {
            errors.Add("loadDate", "La fecha no puede ser futura.");
        }

        var amount = request.Amount is { } rawAmount
            ? Math.Round(rawAmount, 2, MidpointRounding.AwayFromZero)
            : (decimal?)null;
        if (amount is null)
        {
            errors.Add("amount", "El importe es obligatorio.");
        }
        else if (amount <= 0)
        {
            errors.Add("amount", "El importe debe ser mayor que cero.");
        }
        else if (amount > MaxAmount)
        {
            errors.Add("amount", $"El importe no puede exceder {MaxAmount.ToString("N2", CultureInfo.InvariantCulture)}.");
        }

        var pricePerLiter = request.PricePerLiter is { } rawPrice
            ? Math.Round(rawPrice, 3, MidpointRounding.AwayFromZero)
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

        var liters = 0m;
        if (!errors.Any)
        {
            liters = Math.Round(amount!.Value / pricePerLiter!.Value, 2, MidpointRounding.AwayFromZero);
            if (liters <= 0)
            {
                errors.Add("amount", "El importe es demasiado pequeño para el precio por litro indicado.");
            }
            else if (liters > MaxLiters)
            {
                errors.Add("amount", $"Los litros resultantes no pueden exceder {MaxLiters.ToString("N2", CultureInfo.InvariantCulture)}.");
            }
        }

        if (errors.Any)
        {
            return Outcome<FuelLoadResponse>.Invalid(errors.ToDictionary());
        }

        var stationName = await db.Set<FuelStation>()
            .AsNoTracking()
            .Where(s => s.Id == stationId!.Value)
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
        // changes never rewrite the load. An unknown card or vehicle saves the load without them.
        var resolution = await driverLookup.ResolveByCardAsync(companyId, cardNumber, cancellationToken);

        var load = new FuelLoad
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CardNumber = cardNumber,
            DriverId = resolution.DriverId,
            VehicleId = resolution.VehicleId,
            FuelStationId = stationId!.Value,
            LoadDate = loadDate!.Value,
            Amount = amount!.Value,
            PricePerLiter = pricePerLiter!.Value,
            Liters = liters,
            CreatedAt = timeProvider.GetUtcNow(),
            CreatedBy = currentUser.Name,
        };
        db.Add(load);

        // The effective tank (catalog or adjusted) is read through Fleet's public service and saved as
        // values on the check, so changing the tank later never rewrites earlier loads.
        var specs = load.VehicleId is { } vehicleId
            ? await vehicleSpecs.GetAsync(vehicleId, cancellationToken)
            : null;
        var reference = specs is null
            ? null
            : await priceLookup.GetReferenceAsync(load.FuelStationId, specs.FuelTypeId, load.LoadDate, cancellationToken);
        var settings = await companySettings.GetAsync(companyId, cancellationToken);
        var input = new ControlInput(
            load.DriverId,
            load.VehicleId,
            load.Liters,
            specs?.TankLiters,
            specs is null ? null : OriginOf(specs.TankSource),
            load.PricePerLiter,
            reference?.Price,
            reference is null ? null : OriginOf(reference.Origin),
            settings.PriceTolerancePercent);
        var checks = LoadCheckRules.Controls
            .Where(control => control != LoadControl.ExpectedConsumption)
            .Select(control =>
            {
                var outcome = FuelControls.Check(control, input);
                return new LoadCheck
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    FuelLoadId = load.Id,
                    Control = control,
                    Result = outcome.Result,
                    Severity = outcome.Severity,
                    Reason = outcome.Reason,
                    Formula = outcome.Formula,
                    Values = outcome.Values,
                    CreatedAt = load.CreatedAt,
                };
            })
            .ToList();
        db.AddRange(checks);

        // Control 3 groups by vehicle and day, so saving this load can change the result of other loads: the
        // group of this day and the next group (whose previous load day may have moved). Everything commits together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (load.VehicleId is { } loadVehicleId)
        {
            await expectedConsumption.ReevaluateAroundAsync(loadVehicleId, load.LoadDate, cancellationToken);
        }
        else
        {
            db.Add(NotEvaluatedExpectedConsumption(load, input));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        checks = await db.Set<LoadCheck>().Where(c => c.FuelLoadId == load.Id).ToListAsync(cancellationToken);

        return Outcome<FuelLoadResponse>.Created(new FuelLoadResponse(
            load.Id,
            load.CardNumber,
            load.FuelStationId,
            stationName,
            load.LoadDate,
            load.Amount,
            load.PricePerLiter,
            load.Liters,
            load.DriverId,
            resolution.DriverName,
            load.VehicleId,
            resolution.VehiclePlate,
            FuelLoadLinkRules.Of(load.DriverId, load.VehicleId),
            LoadCheckRules.Evaluation(checks.Select(c => c.Result)),
            LoadCheckRules.ToResponses(checks)));
    }

    private static LoadCheck NotEvaluatedExpectedConsumption(FuelLoad load, ControlInput input)
    {
        var outcome = FuelControls.CheckExpectedConsumption(input);
        return new LoadCheck
        {
            Id = Guid.NewGuid(),
            CompanyId = load.CompanyId,
            FuelLoadId = load.Id,
            Control = LoadControl.ExpectedConsumption,
            Result = outcome.Result,
            Severity = outcome.Severity,
            Reason = outcome.Reason,
            Formula = outcome.Formula,
            Values = outcome.Values,
            CreatedAt = load.CreatedAt,
        };
    }

    private static LoadCheckValueOrigin OriginOf(VehicleValueSource source) => source switch
    {
        VehicleValueSource.Catalog => LoadCheckValueOrigin.Catalog,
        VehicleValueSource.Adjusted => LoadCheckValueOrigin.Adjusted,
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