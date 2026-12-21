using Combustible.Api.Common.Results;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

/// <summary>Period options of the report filters of a company. Owned by ClientsAndAccess; the reports themselves accept any number of days.</summary>
public class ReportPeriodService(AppDbContext db, AuditLogService auditLog, TimeProvider timeProvider)
{
    public const string DuplicateMessage = "Ya existe ese periodo.";
    public const string DaysRangeMessage = "Los días deben estar entre 1 y 365.";
    public const string LastPeriodMessage = "Debe quedar al menos un periodo.";
    public const string DefaultRequiredMessage = "Debe haber un periodo predeterminado; marca otro como predeterminado.";
    public const string MaxPeriodsMessage = "No puede haber más de 12 periodos por reporte.";

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<Outcome<IReadOnlyList<ReportPeriodResponse>>> ListAsync(
        string? scopeText,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        ReportScope? scope = null;
        if (!string.IsNullOrWhiteSpace(scopeText))
        {
            if (!TryParseScope(scopeText, out var parsed))
            {
                return Outcome<IReadOnlyList<ReportPeriodResponse>>.Invalid(InvalidScope());
            }

            scope = parsed;
        }

        var scopes = scope is { } one ? [one] : ReportPeriodDefaults.Scopes.ToList();
        foreach (var item in scopes)
        {
            await EnsureDefaultsAsync(companyId, item, cancellationToken);
        }

        var periods = await db.Set<ReportPeriod>()
            .AsNoTracking()
            .Where(p => scope == null || p.Scope == scope)
            .OrderBy(p => p.Scope).ThenBy(p => p.Days)
            .ToListAsync(cancellationToken);
        return Outcome<IReadOnlyList<ReportPeriodResponse>>.Ok(periods.Select(ToResponse).ToList());
    }

    public async Task<Outcome<ReportPeriodResponse>> CreateAsync(
        CreateReportPeriodRequest request,
        Guid companyId,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!TryParseScope(request.Scope, out var scope))
        {
            errors["scope"] = InvalidScope()["scope"];
        }

        if (ValidateDays(request.Days) is { } daysError)
        {
            errors["days"] = [daysError];
        }

        if (errors.Count > 0)
        {
            return Outcome<ReportPeriodResponse>.Invalid(errors);
        }

        var days = request.Days!.Value;
        var existing = await db.Set<ReportPeriod>().Where(p => p.Scope == scope).ToListAsync(cancellationToken);
        if (existing.Any(p => p.Days == days))
        {
            return Invalid("days", DuplicateMessage);
        }

        if (existing.Count >= ReportPeriodDefaults.MaxPerScope)
        {
            return Invalid("scope", MaxPeriodsMessage);
        }

        var period = new ReportPeriod
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Scope = scope,
            Days = days,
            IsDefault = request.IsDefault || existing.Count == 0,
            CreatedAt = timeProvider.GetUtcNow(),
        };

        return await SaveSwitchingDefaultAsync(
            period,
            isNew: true,
            Outcome<ReportPeriodResponse>.Created,
            () => auditLog.Record(
                companyId,
                AuditAction.Created,
                nameof(ReportPeriod),
                period.Id,
                $"Agregó el periodo de reporte de {period.Days} días ({ScopeLabel(scope)})",
                after: PeriodValues.From(period)),
            cancellationToken);
    }

    public async Task<Outcome<ReportPeriodResponse>> UpdateAsync(
        Guid id,
        UpdateReportPeriodRequest request,
        CancellationToken cancellationToken)
    {
        var period = await db.Set<ReportPeriod>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (period is null)
        {
            return NotFound(id);
        }

        if (ValidateDays(request.Days) is { } daysError)
        {
            return Invalid("days", daysError);
        }

        if (!request.IsDefault && period.IsDefault)
        {
            return Invalid("isDefault", DefaultRequiredMessage);
        }

        var days = request.Days!.Value;
        var siblings = await db.Set<ReportPeriod>().Where(p => p.Scope == period.Scope && p.Id != id).ToListAsync(cancellationToken);
        if (siblings.Any(p => p.Days == days))
        {
            return Invalid("days", DuplicateMessage);
        }

        var before = PeriodValues.From(period);
        period.Days = days;
        period.IsDefault = request.IsDefault;
        return await SaveSwitchingDefaultAsync(
            period,
            isNew: false,
            Outcome<ReportPeriodResponse>.Ok,
            () =>
            {
                if (AuditDiff.Changes(before, PeriodValues.From(period)) is not null)
                {
                    auditLog.Record(
                        period.CompanyId,
                        AuditAction.Updated,
                        nameof(ReportPeriod),
                        period.Id,
                        $"Cambió el periodo de reporte de {before.Days} a {period.Days} días ({ScopeLabel(period.Scope)})",
                        before,
                        PeriodValues.From(period));
                }
            },
            cancellationToken);
    }

    public async Task<Outcome<ReportPeriodResponse>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var period = await db.Set<ReportPeriod>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (period is null)
        {
            return NotFound(id);
        }

        var siblings = await db.Set<ReportPeriod>().Where(p => p.Scope == period.Scope && p.Id != id).ToListAsync(cancellationToken);
        if (siblings.Count == 0)
        {
            return Invalid("id", LastPeriodMessage);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Remove(period);
        auditLog.Record(
            period.CompanyId,
            AuditAction.Removed,
            nameof(ReportPeriod),
            period.Id,
            $"Quitó el periodo de reporte de {period.Days} días ({ScopeLabel(period.Scope)})",
            before: PeriodValues.From(period));
        await db.SaveChangesAsync(cancellationToken);
        if (period.IsDefault)
        {
            siblings.MinBy(p => p.Days)!.IsDefault = true;
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Outcome<ReportPeriodResponse>.Ok(ToResponse(period));
    }

    private async Task EnsureDefaultsAsync(Guid companyId, ReportScope scope, CancellationToken cancellationToken)
    {
        if (await db.Set<ReportPeriod>().AnyAsync(p => p.Scope == scope, cancellationToken))
        {
            return;
        }

        var created = ReportPeriodDefaults.CreateFor(companyId, scope, timeProvider.GetUtcNow()).ToList();
        db.AddRange(created);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent request created them first.
            foreach (var period in created)
            {
                db.Entry(period).State = EntityState.Detached;
            }
        }
    }

    /// <summary>Saves the period; when it becomes the default, the previous default is cleared first in the same transaction.</summary>
    private async Task<Outcome<ReportPeriodResponse>> SaveSwitchingDefaultAsync(
        ReportPeriod period,
        bool isNew,
        Func<ReportPeriodResponse, Outcome<ReportPeriodResponse>> success,
        Action recordAudit,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (period.IsDefault)
            {
                await db.Set<ReportPeriod>()
                    .Where(p => p.Scope == period.Scope && p.IsDefault && p.Id != period.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(p => p.IsDefault, false), cancellationToken);
            }

            if (isNew)
            {
                db.Add(period);
            }

            recordAudit();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return Invalid("days", DuplicateMessage);
        }

        return success(ToResponse(period));
    }

    private static string ScopeLabel(ReportScope scope) => scope switch
    {
        ReportScope.Dashboard => "tablero",
        ReportScope.Performance => "rendimiento",
        _ => scope.ToString(),
    };

    private static string? ValidateDays(int? days) => days switch
    {
        null => "Los días son obligatorios.",
        < ReportPeriodDefaults.MinDays or > ReportPeriodDefaults.MaxDays => DaysRangeMessage,
        _ => null,
    };

    private static bool TryParseScope(string? text, out ReportScope scope) =>
        Enum.GetNames<ReportScope>().Contains(text?.Trim(), StringComparer.OrdinalIgnoreCase)
        & Enum.TryParse(text?.Trim(), ignoreCase: true, out scope);

    private static Dictionary<string, string[]> InvalidScope() => new()
    {
        ["scope"] = [$"El reporte debe ser {string.Join(" o ", Enum.GetNames<ReportScope>())}."],
    };

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation };

    private static Outcome<ReportPeriodResponse> Invalid(string field, string message) =>
        Outcome<ReportPeriodResponse>.Invalid(new Dictionary<string, string[]> { [field] = [message] });

    private static Outcome<ReportPeriodResponse> NotFound(Guid id) =>
        Outcome<ReportPeriodResponse>.NotFound($"No existe el periodo '{id}'.");

    /// <summary>A period as the change log keeps it: its report, days and whether it is the default.</summary>
    private sealed record PeriodValues(ReportScope Scope, int Days, bool IsDefault)
    {
        public static PeriodValues From(ReportPeriod period) => new(period.Scope, period.Days, period.IsDefault);
    }

    private static ReportPeriodResponse ToResponse(ReportPeriod period) =>
        new(period.Id, period.Scope, period.Days, period.IsDefault);
}