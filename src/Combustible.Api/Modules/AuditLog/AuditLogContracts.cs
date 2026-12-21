namespace Combustible.Api.Modules.AuditLog;

/// <param name="Before">JSON with only the fields that changed, as they were.</param>
/// <param name="After">JSON with only the fields that changed, as they are now.</param>
public record AuditEntryResponse(
    Guid Id,
    Guid? CompanyId,
    string? CompanyName,
    DateTimeOffset OccurredAt,
    string UserName,
    AuditAction Action,
    string EntityType,
    Guid? EntityId,
    string Summary,
    string? Before,
    string? After);