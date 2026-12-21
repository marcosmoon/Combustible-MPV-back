using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Common.Results;
using Combustible.Api.Common.Time;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.AuditLog;

/// <summary>Writes and reads the change log. The log is append-only: there is no way to edit or delete an entry.</summary>
public class AuditLogService(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    private const int MaxPageSize = 100;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Adds an entry to the context without saving: the caller's own <c>SaveChanges</c> commits it in the same transaction as the audited change.
    /// <paramref name="before"/> and <paramref name="after"/> hold only the fields that changed (see <see cref="AuditDiff"/>).
    /// Never pass passwords, tokens or other secrets.
    /// </summary>
    public void Record(
        Guid? companyId,
        AuditAction action,
        string entityType,
        Guid? entityId,
        string summary,
        object? before = null,
        object? after = null) =>
        db.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            OccurredAt = timeProvider.GetUtcNow(),
            UserName = currentUser.Name,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Summary = summary,
            Before = before is null ? null : JsonSerializer.Serialize(before, JsonOptions),
            After = after is null ? null : JsonSerializer.Serialize(after, JsonOptions),
        });

    public async Task<Outcome<PagedResponse<AuditEntryResponse>>> ListAsync(
        Guid? companyId,
        string? entityType,
        string? userName,
        DateOnly? from,
        DateOnly? to,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (from is { } start && to is { } end && start > end)
        {
            return Outcome<PagedResponse<AuditEntryResponse>>.Invalid(new Dictionary<string, string[]>
            {
                ["from"] = ["La fecha inicial no puede ser posterior a la final."],
            });
        }

        var query = db.Set<AuditEntry>().AsNoTracking();
        if (companyId is { } filterCompany)
        {
            query = query.Where(e => e.CompanyId == filterCompany);
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var filterType = entityType.Trim();
            query = query.Where(e => e.EntityType == filterType);
        }

        if (!string.IsNullOrWhiteSpace(userName))
        {
            var filterUser = userName.Trim();
            query = query.Where(e => e.UserName == filterUser);
        }

        if (from is { } filterFrom && filterFrom > DateOnly.MinValue)
        {
            var startOfDay = MexicoTime.EndOfDay(filterFrom.AddDays(-1));
            query = query.Where(e => e.OccurredAt >= startOfDay);
        }

        if (to is { } filterTo)
        {
            var endOfDay = MexicoTime.EndOfDay(filterTo);
            query = query.Where(e => e.OccurredAt < endOfDay);
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.OccurredAt).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AuditEntryResponse(
                e.Id,
                e.CompanyId,
                db.Set<Client>().Where(c => c.Id == e.CompanyId).Select(c => c.Name).FirstOrDefault(),
                e.OccurredAt,
                e.UserName,
                e.Action,
                e.EntityType,
                e.EntityId,
                e.Summary,
                e.Before,
                e.After))
            .ToListAsync(cancellationToken);

        return Outcome<PagedResponse<AuditEntryResponse>>.Ok(new PagedResponse<AuditEntryResponse>(items, page, pageSize, total));
    }
}