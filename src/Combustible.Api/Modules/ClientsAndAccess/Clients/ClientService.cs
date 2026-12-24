using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public class ClientService(
    AppDbContext db,
    ICorporateDirectory directory,
    ICurrentUser currentUser,
    AuditLogService auditLog,
    TimeProvider timeProvider)
{
    public const string DuplicateMessage = "La empresa ya está activada.";
    public const string NotInDirectoryMessage = "La empresa no existe en la corporativa.";

    public const string NoCountryMessage = "La empresa no tiene país configurado en la corporativa.";
    public const string UnsupportedCountryMessage = "El servicio todavía no opera en el país de la empresa. Por ahora solo México.";

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task<IReadOnlyList<ClientResponse>> ListAsync(CancellationToken cancellationToken) =>
        await db.Set<Client>()
            .AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new ClientResponse(c.Id, c.ExternalId, c.Name, c.ActivatedAt, c.CountryCode))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AvailableCompanyResponse>> ListAvailableAsync(CancellationToken cancellationToken)
    {
        var companies = await directory.ListCompaniesAsync(cancellationToken);
        var activatedIds = (await db.Set<Client>()
                .AsNoTracking()
                .Select(c => c.ExternalId)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return companies
            .Where(c => !activatedIds.Contains(c.ExternalId))
            .OrderBy(c => c.Name).ThenBy(c => c.ExternalId)
            .Select(c => new AvailableCompanyResponse(c.ExternalId, c.Name, c.Rfc))
            .ToList();
    }

    public async Task<ActivateClientOutcome> ActivateAsync(ActivateClientRequest request, CancellationToken cancellationToken)
    {
        var externalId = request.ExternalId?.Trim();
        if (string.IsNullOrEmpty(externalId))
        {
            return ActivateClientOutcome.Invalid(new Dictionary<string, string[]>
            {
                ["externalId"] = ["Selecciona una empresa de la corporativa."],
            });
        }

        var company = (await directory.ListCompaniesAsync(cancellationToken))
            .FirstOrDefault(c => string.Equals(c.ExternalId, externalId, StringComparison.OrdinalIgnoreCase));
        if (company is null)
        {
            return ActivateClientOutcome.Invalid(new Dictionary<string, string[]>
            {
                ["externalId"] = [NotInDirectoryMessage],
            });
        }

        if (await db.Set<Client>().AnyAsync(c => c.ExternalId == company.ExternalId, cancellationToken))
        {
            return ActivateClientOutcome.Conflict(DuplicateMessage);
        }

        var countryCode = company.CountryCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(countryCode) || !SupportedCountries.IsSupported(countryCode))
        {
            return ActivateClientOutcome.Invalid(new Dictionary<string, string[]>
            {
                ["externalId"] = [string.IsNullOrEmpty(countryCode) ? NoCountryMessage : UnsupportedCountryMessage],
            });
        }

        var now = timeProvider.GetUtcNow();
        var client = new Client
        {
            Id = Guid.NewGuid(),
            ExternalId = company.ExternalId,
            Name = company.Name,
            CountryCode = countryCode,
            ActivatedAt = now,
            ActivatedBy = currentUser.Name,
        };
        var settings = new ClientSettings
        {
            CompanyId = client.Id,
            PerformanceTolerancePercent = ClientSettingsDefaults.PerformanceTolerancePercent,
            PriceTolerancePercent = ClientSettingsDefaults.PriceTolerancePercent,
            DefaultKmPerDay = ClientSettingsDefaults.DefaultKmPerDay,
            SplittingWindowHours = ClientSettingsDefaults.SplittingWindowHours,
            RestrictedHoursStart = ClientSettingsDefaults.RestrictedHoursStart,
            RestrictedHoursEnd = ClientSettingsDefaults.RestrictedHoursEnd,
            CapMarginPercent = ClientSettingsDefaults.CapMarginPercent,
            DefaultDistanceKm = ClientSettingsDefaults.DefaultDistanceKm,
            TicketDeadlineDays = ClientSettingsDefaults.TicketDeadlineDays,
            TicketAmountTolerancePercent = ClientSettingsDefaults.TicketAmountTolerancePercent,
            IdentityMode = ClientSettingsDefaults.IdentityMode,
            AmountCapMode = ClientSettingsDefaults.AmountCapMode,
            GpsMode = ClientSettingsDefaults.GpsMode,
            OdometerPhotoMode = ClientSettingsDefaults.OdometerPhotoMode,
            AllowTollRoads = ClientSettingsDefaults.AllowTollRoads,
            DeviationMarginPercent = ClientSettingsDefaults.DeviationMarginPercent,
            CreatedAt = now,
            CreatedBy = currentUser.Name,
        };
        db.AddRange(client, settings);
        db.AddRange(ReportPeriodDefaults.CreateForAllScopes(client.Id, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return ActivateClientOutcome.Conflict(DuplicateMessage);
        }

        return ActivateClientOutcome.Created(new ClientResponse(client.Id, client.ExternalId, client.Name, client.ActivatedAt, client.CountryCode));
    }

    public async Task<ClientSettingsResponse?> GetSettingsAsync(Guid clientId, CancellationToken cancellationToken) =>
        await db.Set<ClientSettings>()
            .AsNoTracking()
            .Where(settings => settings.CompanyId == clientId)
            .Join(
                db.Set<Client>(),
                settings => settings.CompanyId,
                client => client.Id,
                (settings, client) => new ClientSettingsResponse(
                    client.Id,
                    client.Name,
                    settings.PerformanceTolerancePercent,
                    settings.PriceTolerancePercent,
                    settings.DefaultKmPerDay,
                    settings.SplittingWindowHours,
                    settings.RestrictedHoursStart,
                    settings.RestrictedHoursEnd,
                    settings.CapMarginPercent,
                    settings.DefaultDistanceKm,
                    settings.TicketDeadlineDays,
                    settings.TicketAmountTolerancePercent,
                    settings.IdentityMode,
                    settings.AmountCapMode,
                    settings.GpsMode,
                    settings.OdometerPhotoMode,
                    settings.UpdatedAt,
                    settings.UpdatedBy,
            settings.AllowTollRoads,
            settings.FixedPricePerLiter,
            settings.DeviationMarginPercent))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<UpdateClientSettingsOutcome> UpdateSettingsAsync(
        Guid clientId,
        UpdateClientSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var client = await db.Set<Client>()
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == clientId, cancellationToken);
        if (client is null)
        {
            return UpdateClientSettingsOutcome.NotFound();
        }

        var errors = ValidateSettings(request);
        if (errors.Count > 0)
        {
            return UpdateClientSettingsOutcome.Invalid(errors);
        }

        var settings = await db.Set<ClientSettings>()
            .SingleOrDefaultAsync(s => s.CompanyId == clientId, cancellationToken);
        if (settings is null)
        {
            return UpdateClientSettingsOutcome.NotFound();
        }

        var before = SettingsValues.From(settings);
        settings.PerformanceTolerancePercent = RoundToStoredPrecision(request.PerformanceTolerancePercent!.Value);
        settings.PriceTolerancePercent = RoundToStoredPrecision(request.PriceTolerancePercent!.Value);
        settings.DefaultKmPerDay = RoundToStoredPrecision(request.DefaultKmPerDay!.Value);
        settings.SplittingWindowHours = Math.Round(request.SplittingWindowHours!.Value, decimals: 1, MidpointRounding.AwayFromZero);
        settings.RestrictedHoursStart = (byte)request.RestrictedHoursStart!.Value;
        settings.RestrictedHoursEnd = (byte)request.RestrictedHoursEnd!.Value;
        settings.CapMarginPercent = RoundToStoredPrecision(request.CapMarginPercent!.Value);
        settings.DefaultDistanceKm = RoundToStoredPrecision(request.DefaultDistanceKm!.Value);
        settings.TicketDeadlineDays = request.TicketDeadlineDays!.Value;
        settings.TicketAmountTolerancePercent = RoundToStoredPrecision(request.TicketAmountTolerancePercent!.Value);
        settings.IdentityMode = request.IdentityMode!.Value;
        settings.AmountCapMode = request.AmountCapMode!.Value;
        settings.GpsMode = request.GpsMode!.Value;
        settings.OdometerPhotoMode = request.OdometerPhotoMode!.Value;
        settings.AllowTollRoads = request.AllowTollRoads ?? settings.AllowTollRoads;
        settings.FixedPricePerLiter = request.FixedPricePerLiter is { } fixedPrice ? RoundToStoredPrecision(fixedPrice) : null;
        settings.DeviationMarginPercent = request.DeviationMarginPercent is { } margin
            ? RoundToStoredPrecision(margin)
            : settings.DeviationMarginPercent;
        settings.UpdatedAt = timeProvider.GetUtcNow();
        settings.UpdatedBy = currentUser.Name;
        if (AuditDiff.Changes(before, SettingsValues.From(settings)) is { } changes)
        {
            auditLog.Record(clientId, AuditAction.Updated, nameof(ClientSettings), clientId, "Cambió las reglas de la empresa", changes.Before, changes.After);
        }

        await db.SaveChangesAsync(cancellationToken);

        return UpdateClientSettingsOutcome.Updated(ToSettingsResponse(client, settings));
    }

    /// <summary>The editable rules of a client, compared before and after an update to build the change log entry.</summary>
    private sealed record SettingsValues(
        decimal PerformanceTolerancePercent,
        decimal PriceTolerancePercent,
        decimal DefaultKmPerDay,
        decimal SplittingWindowHours,
        byte RestrictedHoursStart,
        byte RestrictedHoursEnd,
        decimal CapMarginPercent,
        decimal DefaultDistanceKm,
        int TicketDeadlineDays,
        decimal TicketAmountTolerancePercent,
        ControlMode IdentityMode,
        ControlMode AmountCapMode,
        ControlMode GpsMode,
        ControlMode OdometerPhotoMode,
        bool AllowTollRoads,
        decimal? FixedPricePerLiter,
        decimal DeviationMarginPercent)
    {
        public static SettingsValues From(ClientSettings settings) =>
            new(
                settings.PerformanceTolerancePercent,
                settings.PriceTolerancePercent,
                settings.DefaultKmPerDay,
                settings.SplittingWindowHours,
                settings.RestrictedHoursStart,
                settings.RestrictedHoursEnd,
                settings.CapMarginPercent,
                settings.DefaultDistanceKm,
                settings.TicketDeadlineDays,
                settings.TicketAmountTolerancePercent,
                settings.IdentityMode,
                settings.AmountCapMode,
                settings.GpsMode,
                settings.OdometerPhotoMode,
                settings.AllowTollRoads,
                settings.FixedPricePerLiter,
                settings.DeviationMarginPercent);
    }

    private static ClientSettingsResponse ToSettingsResponse(Client client, ClientSettings settings) =>
        new(
            client.Id,
            client.Name,
            settings.PerformanceTolerancePercent,
            settings.PriceTolerancePercent,
            settings.DefaultKmPerDay,
            settings.SplittingWindowHours,
            settings.RestrictedHoursStart,
            settings.RestrictedHoursEnd,
            settings.CapMarginPercent,
            settings.DefaultDistanceKm,
            settings.TicketDeadlineDays,
            settings.TicketAmountTolerancePercent,
            settings.IdentityMode,
            settings.AmountCapMode,
            settings.GpsMode,
            settings.OdometerPhotoMode,
            settings.UpdatedAt,
            settings.UpdatedBy,
            settings.AllowTollRoads,
            settings.FixedPricePerLiter,
            settings.DeviationMarginPercent);

    private static Dictionary<string, string[]> ValidateSettings(UpdateClientSettingsRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        CheckTolerance(errors, "performanceTolerancePercent", request.PerformanceTolerancePercent, "rendimiento");
        CheckTolerance(errors, "priceTolerancePercent", request.PriceTolerancePercent, "precio");
        if (request.DefaultKmPerDay is not decimal kmPerDay)
        {
            errors["defaultKmPerDay"] = ["Captura los km por día por defecto."];
        }
        else if (RoundToStoredPrecision(kmPerDay) <= 0)
        {
            errors["defaultKmPerDay"] = ["Los km por día por defecto deben ser mayores que cero."];
        }
        else if (RoundToStoredPrecision(kmPerDay) > ClientSettingsDefaults.MaxKmPerDay)
        {
            errors["defaultKmPerDay"] = ["Los km por día por defecto no pueden ser mayores que 999,999.99."];
        }

        CheckCapMargin(errors, request.CapMarginPercent);
        CheckDefaultDistance(errors, request.DefaultDistanceKm);
        CheckTicketDeadlineDays(errors, request.TicketDeadlineDays);
        CheckTicketAmountTolerance(errors, request.TicketAmountTolerancePercent);
        if (request.FixedPricePerLiter is { } price
            && RoundToStoredPrecision(price) is <= 0 or > ClientSettingsDefaults.MaxFixedPricePerLiter)
        {
            errors["fixedPricePerLiter"] = ["El precio fijo del litro debe ser mayor que 0 y menor que 1,000."];
        }

        if (request.DeviationMarginPercent is { } deviation && RoundToStoredPrecision(deviation) is < 0 or > 100)
        {
            errors["deviationMarginPercent"] = ["El margen de desviación debe estar entre 0 y 100."];
        }
        CheckMode(errors, "identityMode", request.IdentityMode, "identidad");
        CheckMode(errors, "amountCapMode", request.AmountCapMode, "monto tope");
        CheckMode(errors, "gpsMode", request.GpsMode, "presencia en la gasolinera");
        CheckMode(errors, "odometerPhotoMode", request.OdometerPhotoMode, "foto del odómetro");
        CheckSplittingWindow(errors, request.SplittingWindowHours);
        CheckHour(errors, "restrictedHoursStart", request.RestrictedHoursStart, "el inicio");
        CheckHour(errors, "restrictedHoursEnd", request.RestrictedHoursEnd, "el fin");

        return errors;
    }

    private static void CheckCapMargin(Dictionary<string, string[]> errors, decimal? value)
    {
        if (value is not decimal margin)
        {
            errors["capMarginPercent"] = ["Captura el margen del monto tope."];
        }
        else if (RoundToStoredPrecision(margin) is < 0 or > 100)
        {
            errors["capMarginPercent"] = ["El margen del monto tope debe estar entre 0 y 100."];
        }
    }

    private static void CheckTicketDeadlineDays(Dictionary<string, string[]> errors, int? value)
    {
        if (value is not int days)
        {
            errors["ticketDeadlineDays"] = ["Captura el plazo de comprobación."];
        }
        else if (days is < ClientSettingsDefaults.MinTicketDeadlineDays or > ClientSettingsDefaults.MaxTicketDeadlineDays)
        {
            errors["ticketDeadlineDays"] = ["El plazo de comprobación debe estar entre 1 y 90 días."];
        }
    }

    private static void CheckTicketAmountTolerance(Dictionary<string, string[]> errors, decimal? value)
    {
        if (value is not decimal tolerance)
        {
            errors["ticketAmountTolerancePercent"] = ["Captura la tolerancia del monto del ticket."];
        }
        else if (RoundToStoredPrecision(tolerance) is < 0 or > 100)
        {
            errors["ticketAmountTolerancePercent"] = ["La tolerancia del monto del ticket debe estar entre 0 y 100."];
        }
    }

    private static void CheckDefaultDistance(Dictionary<string, string[]> errors, decimal? value)
    {
        if (value is not decimal distance)
        {
            errors["defaultDistanceKm"] = ["Captura la distancia por defecto."];
        }
        else if (RoundToStoredPrecision(distance) <= 0)
        {
            errors["defaultDistanceKm"] = ["La distancia por defecto debe ser mayor que cero."];
        }
        else if (RoundToStoredPrecision(distance) > ClientSettingsDefaults.MaxDefaultDistanceKm)
        {
            errors["defaultDistanceKm"] = ["La distancia por defecto no puede ser mayor que 9,999.99."];
        }
    }

    private static void CheckMode(Dictionary<string, string[]> errors, string field, ControlMode? value, string label)
    {
        if (value is not ControlMode mode || !Enum.IsDefined(mode))
        {
            errors[field] = [$"Captura el modo del control de {label} (Blocking o Informative)."];
        }
    }

    private static void CheckSplittingWindow(Dictionary<string, string[]> errors, decimal? value)
    {
        if (value is not decimal window)
        {
            errors["splittingWindowHours"] = ["Captura la ventana de fraccionamiento."];
        }
        else if (Math.Round(window, decimals: 1, MidpointRounding.AwayFromZero) is <= 0 or > ClientSettingsDefaults.MaxSplittingWindowHours)
        {
            errors["splittingWindowHours"] = ["La ventana de fraccionamiento debe ser mayor que 0 y no más de 168 horas."];
        }
    }

    private static void CheckHour(Dictionary<string, string[]> errors, string field, int? value, string label)
    {
        if (value is not int hour)
        {
            errors[field] = [$"Captura {label} del horario restringido."];
        }
        else if (hour is < 0 or > ClientSettingsDefaults.MaxHour)
        {
            errors[field] = [$"{char.ToUpperInvariant(label[0])}{label[1..]} del horario restringido debe ser una hora entre 0 y 23."];
        }
    }

    private static void CheckTolerance(
        Dictionary<string, string[]> errors,
        string field,
        decimal? value,
        string label)
    {
        if (value is not decimal tolerance)
        {
            errors[field] = [$"Captura la tolerancia de {label}."];
        }
        else if (RoundToStoredPrecision(tolerance) is < 0 or > 100)
        {
            errors[field] = [$"La tolerancia de {label} debe estar entre 0 y 100."];
        }
    }

    private static decimal RoundToStoredPrecision(decimal value) =>
        Math.Round(value, decimals: 2, MidpointRounding.AwayFromZero);
}