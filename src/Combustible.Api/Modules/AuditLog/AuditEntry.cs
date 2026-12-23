namespace Combustible.Api.Modules.AuditLog;

/// <summary>
/// One line of the change log: who changed what and when. The table is append-only: entries are never edited or deleted.
/// Never put passwords, tokens or other secrets in <see cref="Before"/> or <see cref="After"/>.
/// </summary>
public class AuditEntry
{
    public Guid Id { get; init; }

    /// <summary>Company the change belongs to; null for changes that are not tied to one company. Only superadmins read this table, so it has no company filter.</summary>
    public Guid? CompanyId { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public required string UserName { get; init; }

    public AuditAction Action { get; init; }

    public required string EntityType { get; init; }

    public Guid? EntityId { get; init; }

    /// <summary>Readable description in Spanish, e.g. "Cambió las reglas de la empresa".</summary>
    public required string Summary { get; init; }

    /// <summary>JSON with only the fields that changed, as they were before.</summary>
    public string? Before { get; init; }

    /// <summary>JSON with only the fields that changed, as they are now.</summary>
    public string? After { get; init; }
}

public enum AuditAction
{
    Created,
    Updated,
    Removed,
    StatusChanged,
    Reviewed,
    Reopened,
    Corrected,
    Released,
}