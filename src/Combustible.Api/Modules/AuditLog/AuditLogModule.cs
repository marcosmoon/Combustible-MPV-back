namespace Combustible.Api.Modules.AuditLog;

public static class AuditLogModule
{
    public static IServiceCollection AddAuditLogModule(this IServiceCollection services) =>
        services.AddScoped<AuditLogService>();
}