using Combustible.Api.Modules.Alerts.ListAlerts;

namespace Combustible.Api.Modules.Alerts;

public static class AlertsModule
{
    public static IServiceCollection AddAlertsModule(this IServiceCollection services) =>
        services
            .AddScoped<AlertService>()
            .AddScoped<AlertSummaryService>();
}