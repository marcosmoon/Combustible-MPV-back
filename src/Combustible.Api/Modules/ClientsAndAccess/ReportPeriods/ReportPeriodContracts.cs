namespace Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

public record ReportPeriodResponse(Guid Id, ReportScope Scope, int Days, bool IsDefault);

public record CreateReportPeriodRequest(string? Scope, int? Days, bool IsDefault);

public record UpdateReportPeriodRequest(int? Days, bool IsDefault);