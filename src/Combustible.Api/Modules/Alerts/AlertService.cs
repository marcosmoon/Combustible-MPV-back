using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.Alerts.ListAlerts;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.Alerts;

/// <summary>Lists the alerts of the company and writes their review columns; the check result itself is never touched.</summary>
public class AlertService(AppDbContext db, ICurrentUser currentUser, AuditLogService auditLog, TimeProvider timeProvider)
{
    public const int MaxPageSize = 100;
    public const int MaxNoteLength = 140;

    /// <summary>Not reviewed first, then by severity (critical, medium, low) and newest load first.</summary>
    public async Task<Outcome<PagedResponse<AlertResponse>>> ListAsync(
        AlertReviewStatus? status,
        LoadCheckSeverity? severity,
        Guid? vehicleId,
        DateOnly? from,
        DateOnly? to,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (from is { } start && to is { } end && start > end)
        {
            return Outcome<PagedResponse<AlertResponse>>.Invalid(new Dictionary<string, string[]>
            {
                ["from"] = ["La fecha inicial no puede ser posterior a la final."],
            });
        }

        if (vehicleId is { } id && !await db.Set<Vehicle>().AnyAsync(v => v.Id == id, cancellationToken))
        {
            return Outcome<PagedResponse<AlertResponse>>.NotFound($"No existe el vehículo '{id}'.");
        }

        var query = Rows();
        if (status is { } filterStatus)
        {
            query = query.Where(r => r.Check.ReviewStatus == filterStatus);
        }

        if (severity is { } filterSeverity)
        {
            query = query.Where(r => r.Check.Severity == filterSeverity);
        }

        if (vehicleId is { } filterVehicle)
        {
            query = query.Where(r => r.Load.VehicleId == filterVehicle);
        }

        if (from is { } filterFrom)
        {
            query = query.Where(r => r.Load.LoadDate >= filterFrom);
        }

        if (to is { } filterTo)
        {
            query = query.Where(r => r.Load.LoadDate <= filterTo);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(r => r.Check.ReviewStatus == AlertReviewStatus.Open ? 0 : 1)
            .ThenBy(r => r.Check.Severity == LoadCheckSeverity.Critical ? 0 : r.Check.Severity == LoadCheckSeverity.Medium ? 1 : 2)
            .ThenByDescending(r => r.Load.LoadDate)
            .ThenByDescending(r => r.Load.LoadTime)
            .ThenBy(r => r.Check.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return Outcome<PagedResponse<AlertResponse>>.Ok(new PagedResponse<AlertResponse>(
            await ToResponsesAsync(rows, cancellationToken),
            page,
            pageSize,
            total));
    }

    public async Task<Outcome<AlertResponse>> ReviewAsync(Guid checkId, ReviewAlertRequest request, CancellationToken cancellationToken)
    {
        var note = request.Note?.Trim();
        var errors = new Dictionary<string, string[]>();
        if (request.Reason is not { } reason || !Enum.IsDefined(reason))
        {
            errors["reason"] = ["Elige el motivo de la revisión."];
        }

        if (note is { Length: > MaxNoteLength })
        {
            errors["note"] = [$"El comentario no puede pasar de {MaxNoteLength} caracteres."];
        }

        var check = await FindAlertAsync(checkId, cancellationToken);
        if (check is null)
        {
            return Outcome<AlertResponse>.NotFound($"No existe la alerta '{checkId}'.");
        }

        if (errors.Count > 0)
        {
            return Outcome<AlertResponse>.Invalid(errors);
        }

        var before = ReviewValues.From(check);
        check.MarkReviewed(request.Reason!.Value, string.IsNullOrEmpty(note) ? null : note, currentUser.Name, timeProvider.GetUtcNow());
        auditLog.Record(
            check.CompanyId,
            AuditAction.Reviewed,
            nameof(LoadCheck),
            check.Id,
            $"Revisó la alerta ({ReasonLabel(check.ReviewReason!.Value)})",
            before,
            ReviewValues.From(check));
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(checkId, cancellationToken);
    }

    public async Task<Outcome<AlertResponse>> ReopenAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var check = await FindAlertAsync(checkId, cancellationToken);
        if (check is null)
        {
            return Outcome<AlertResponse>.NotFound($"No existe la alerta '{checkId}'.");
        }

        if (check.ReviewStatus == AlertReviewStatus.Reviewed)
        {
            var before = ReviewValues.From(check);
            check.Reopen();
            auditLog.Record(check.CompanyId, AuditAction.Reopened, nameof(LoadCheck), check.Id, "Reabrió la alerta", before, ReviewValues.From(check));
        }

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(checkId, cancellationToken);
    }

    private static string ReasonLabel(AlertReviewReason reason) => reason switch
    {
        AlertReviewReason.ConfirmedDeviation => "desviación confirmada",
        AlertReviewReason.Justified => "justificada",
        AlertReviewReason.DataError => "error de datos",
        _ => reason.ToString(),
    };

    private async Task<Outcome<AlertResponse>> GetAsync(Guid checkId, CancellationToken cancellationToken)
    {
        var row = await Rows().SingleAsync(r => r.Check.Id == checkId, cancellationToken);
        return Outcome<AlertResponse>.Ok((await ToResponsesAsync([row], cancellationToken))[0]);
    }

    /// <summary>The company query filters make the check of another company invisible, so it is a 404 like a check that is not an alert.</summary>
    private async Task<LoadCheck?> FindAlertAsync(Guid checkId, CancellationToken cancellationToken) =>
        await AlertChecks.Listed(db).SingleOrDefaultAsync(c => c.Id == checkId, cancellationToken);

    private IQueryable<Row> Rows() =>
        from c in AlertChecks.Listed(db).AsNoTracking()
        join l in db.Set<FuelLoad>() on c.FuelLoadId equals l.Id
        join v in db.Set<Vehicle>() on l.VehicleId equals v.Id into vehicles
        from v in vehicles.DefaultIfEmpty()
        join d in db.Set<Driver>() on l.DriverId equals d.Id into drivers
        from d in drivers.DefaultIfEmpty()
        select new Row { Check = c, Load = l, VehiclePlate = v.Plate, DriverName = d.Name };

    private async Task<List<AlertResponse>> ToResponsesAsync(IReadOnlyList<Row> rows, CancellationToken cancellationToken)
    {
        var unauthorized = rows.Where(r => r.Load.Authorization == LoadAuthorization.Unauthorized).Select(r => r.Load.Id).ToList();
        var reasons = (await db.Set<LoadCheck>()
                    .AsNoTracking()
                    .Where(c => unauthorized.Contains(c.FuelLoadId) && c.Result == LoadCheckResult.Alert)
                    .Select(c => new { c.FuelLoadId, c.Control })
                    .ToListAsync(cancellationToken))
                .ToLookup(c => c.FuelLoadId, c => c.Control);
        return rows
            .Select(r => ToResponse(r, [.. reasons[r.Load.Id].Order()]))
            .ToList();
    }

    private static AlertResponse ToResponse(Row row, IReadOnlyList<LoadControl> reasons) => new(
        row.Check.Id,
        row.Load.Id,
        row.Load.LoadDate,
        row.Load.LoadTime,
        row.Load.VehicleId,
        row.VehiclePlate,
        row.Load.DriverId,
        row.DriverName,
        row.Check.Control,
        row.Check.Severity ?? throw new InvalidOperationException("An alert always has a severity."),
        LoadCheckRules.PreAuthorizationControls.Contains(row.Check.Control),
        row.Check.Formula,
        row.Check.Values ?? [],
        row.Check.ReviewStatus,
        row.Check.ReviewReason,
        row.Check.ReviewNote,
        row.Check.ReviewedAt,
        row.Check.ReviewedBy,
        row.Load.Authorization == LoadAuthorization.Unauthorized,
        reasons,
        string.Join(' ', (reasons.Count > 0 ? reasons : [row.Check.Control]).Select(AlertDescriptions.Of)));

    /// <summary>The review columns of an alert, kept before and after a review or reopen for the change log.</summary>
    private sealed record ReviewValues(AlertReviewStatus ReviewStatus, AlertReviewReason? ReviewReason, string? ReviewNote)
    {
        public static ReviewValues From(LoadCheck check) => new(check.ReviewStatus, check.ReviewReason, check.ReviewNote);
    }

    private sealed class Row
    {
        public required LoadCheck Check { get; init; }

        public required FuelLoad Load { get; init; }

        public string? VehiclePlate { get; init; }

        public string? DriverName { get; init; }
    }
}