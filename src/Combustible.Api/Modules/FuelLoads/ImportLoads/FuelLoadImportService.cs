using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads.CaptureLoad;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.FuelLoads.ImportLoads;

/// <summary>One line of the file: vehicle (plate) or card, and the station by CRE permit or name, as in the CSV.</summary>
public record ImportFuelLoadRow(
    string? Card,
    string? Plate,
    string? Station,
    DateOnly? LoadDate,
    TimeOnly? LoadTime,
    decimal? Liters,
    decimal? Amount,
    decimal? PricePerLiter,
    int? Odometer,
    decimal? RouteKm,
    string? TicketUuid,
    decimal? TicketAmount);

public record ImportFuelLoadsRequest(IReadOnlyList<ImportFuelLoadRow>? Rows);

/// <summary><c>Row</c> is the 1-based position in the request; the first data line of a CSV is row 1.</summary>
public record ImportFuelLoadError(int Row, string Message);

public record ImportFuelLoadsResponse(int Imported, int Duplicates, IReadOnlyList<ImportFuelLoadError> Errors);

/// <summary>
/// Imports loads one by one through the capture itself, so they get the same rules, controls and re-evaluation of the
/// neighbour loads. Every row commits on its own; a row with an error does not stop the others. A row that matches a load
/// already saved (same card or vehicle, day, minute and amount) is a duplicate and is not captured, so importing the same
/// file twice changes nothing.
/// </summary>
public class FuelLoadImportService(AppDbContext db, FuelLoadService loads)
{
    public const int MaxRows = 500;

    private static readonly Noun VehicleNoun = new("el vehículo", "un vehículo", "revisa la placa");

    private static readonly Noun StationNoun = new("la estación", "una estación", "usa el permiso CRE");

    public async Task<Outcome<ImportFuelLoadsResponse>> ImportAsync(
        ImportFuelLoadsRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        if (request.Rows is not { Count: > 0 } rows)
        {
            return Invalid("El archivo no tiene cargas.");
        }

        if (rows.Count > MaxRows)
        {
            return Invalid($"Importa máximo {MaxRows} cargas por archivo.");
        }

        var vehicles = await db.Set<Vehicle>().AsNoTracking().Select(v => new Named(v.Id, v.Plate, null)).ToListAsync(cancellationToken);
        var stations = await LoadStationsAsync(rows, cancellationToken);

        var errors = new List<ImportFuelLoadError>();
        var imported = 0;
        var duplicates = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var problems = new List<string>();
            var vehicleId = Resolve(row, vehicles, problems);
            var stationId = ResolveStation(row.Station, stations, problems);
            if (problems.Count > 0)
            {
                errors.Add(new ImportFuelLoadError(i + 1, string.Join(" ", problems)));
                continue;
            }

            var capture = new CaptureFuelLoadRequest(
                row.Card,
                vehicleId,
                stationId,
                row.LoadDate,
                row.LoadTime,
                row.Liters,
                row.Amount,
                row.PricePerLiter,
                row.Odometer,
                row.RouteKm,
                row.TicketUuid,
                row.TicketAmount,
                FaceMatch: null,
                GpsOnStation: null,
                OdometerPhoto: null);
            if (await ExistsAsync(capture, cancellationToken))
            {
                duplicates++;
                continue;
            }

            var outcome = await loads.CaptureAsync(capture, companyId, cancellationToken);
            db.ChangeTracker.Clear();
            if (outcome.Status == OutcomeStatus.Created)
            {
                imported++;
            }
            else
            {
                errors.Add(new ImportFuelLoadError(i + 1, MessageOf(outcome)));
            }
        }

        return Outcome<ImportFuelLoadsResponse>.Ok(new ImportFuelLoadsResponse(imported, duplicates, errors));
    }

    /// <summary>The same card (or the same vehicle, by its original or current value) with the same day, minute and amount.</summary>
    private async Task<bool> ExistsAsync(CaptureFuelLoadRequest capture, CancellationToken cancellationToken)
    {
        if (capture.LoadDate is not { } date
            || capture.LoadTime is not { } time
            || FuelLoadService.AmountOf(capture.Liters, capture.Amount, capture.PricePerLiter) is not { } amount)
        {
            return false;
        }

        var query = db.Set<FuelLoad>().AsNoTracking().Where(l => l.LoadDate == date && l.Amount == amount);
        if (capture.VehicleId is { } vehicleId)
        {
            query = query.Where(l => l.VehicleId == vehicleId || l.OriginalVehicleId == vehicleId);
        }
        else
        {
            var card = capture.CardNumber!.Trim();
            query = query.Where(l => l.CardNumber == card);
        }

        var times = await query.Select(l => l.LoadTime).ToListAsync(cancellationToken);
        return times.Any(t => t.Hour == time.Hour && t.Minute == time.Minute);
    }

    /// <summary>Exactly one of plate or card; the plate becomes the vehicle of the company, the card goes as written.</summary>
    private static Guid? Resolve(ImportFuelLoadRow row, List<Named> vehicles, List<string> problems)
    {
        var hasPlate = !string.IsNullOrWhiteSpace(row.Plate);
        var hasCard = !string.IsNullOrWhiteSpace(row.Card);
        if (hasPlate == hasCard)
        {
            problems.Add(hasPlate ? "Indica la placa o la tarjeta, no ambas." : "Falta la placa o la tarjeta.");
            return null;
        }

        return hasPlate ? FindOne(vehicles, row.Plate!.Trim(), VehicleNoun, problems) : null;
    }

    private static Guid? ResolveStation(string? text, List<Named> stations, List<string> problems)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            problems.Add("Falta la estación.");
            return null;
        }

        var byPermit = stations.Where(s => s.Alternate == value).ToList();
        if (byPermit.Count == 1)
        {
            return byPermit[0].Id;
        }

        return byPermit.Count > 1
            ? Ambiguous(value, StationNoun, problems)
            : FindOne(stations, value, StationNoun, problems);
    }

    private static Guid? FindOne(List<Named> items, string name, Noun noun, List<string> problems)
    {
        var matches = items.Where(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        switch (matches.Count)
        {
            case 1:
                return matches[0].Id;
            case 0:
                problems.Add($"No existe {noun.Definite} «{name}».");
                return null;
            default:
                return Ambiguous(name, noun, problems);
        }
    }

    private static Guid? Ambiguous(string name, Noun noun, List<string> problems)
    {
        problems.Add($"Hay más de {noun.Indefinite} que coincide con «{name}»; {noun.Hint}.");
        return null;
    }

    /// <summary>Only the stations the file mentions, by CRE permit or by name.</summary>
    private async Task<List<Named>> LoadStationsAsync(IReadOnlyList<ImportFuelLoadRow> rows, CancellationToken cancellationToken)
    {
        var texts = rows
            .Select(r => r.Station?.Trim())
            .Where(t => !string.IsNullOrEmpty(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => t!)
            .ToList();
        var lowered = texts.Select(t => t.ToLower()).ToList();
        return await db.Set<FuelStation>().AsNoTracking()
            .Where(s => texts.Contains(s.CreId!) || lowered.Contains(s.Name.ToLower()))
            .Select(s => new Named(s.Id, s.Name, s.CreId))
            .ToListAsync(cancellationToken);
    }

    private static string MessageOf(Outcome<FuelLoadResponse> outcome) =>
        outcome.Errors is { Count: > 0 } errors
            ? string.Join(" ", errors.Values.SelectMany(v => v))
            : outcome.Message ?? "No se pudo guardar la carga.";

    private static Outcome<ImportFuelLoadsResponse> Invalid(string message) =>
        Outcome<ImportFuelLoadsResponse>.Invalid(new Dictionary<string, string[]> { ["rows"] = [message] });

    /// <param name="Name">The plate of a vehicle or the name of a station.</param>
    /// <param name="Alternate">The CRE permit of a station.</param>
    private sealed record Named(Guid Id, string Name, string? Alternate);

    private sealed record Noun(string Definite, string Indefinite, string Hint);
}