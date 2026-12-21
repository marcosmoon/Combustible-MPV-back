using Combustible.Api.Modules.Dashboard.SpendReport;
using Combustible.Api.Modules.Dashboard.Summary;
using Combustible.Api.Modules.Dashboard.VehiclePerformance;

namespace Combustible.Api.Modules.Dashboard;

public static class DashboardModule
{
    public static IServiceCollection AddDashboardModule(this IServiceCollection services) =>
        services
            .AddScoped<DashboardService>()
            .AddScoped<VehiclePerformanceService>()
            .AddScoped<SpendReportService>();
}