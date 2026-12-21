using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Combustible.Api.Modules.Fleet.RouteProvider;

/// <summary>Per-user limit of the endpoints that call the route provider, which charges per request.</summary>
public static class RouteProviderRateLimit
{
    public const string Policy = "route-provider";
    public const string PermitsSetting = "RouteProvider:RequestsPerMinute";

    private const int DefaultPermits = 30;

    public static IServiceCollection AddRouteProviderRateLimit(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Policy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue("sub") ?? context.User.Identity?.Name ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue(PermitsSetting, DefaultPermits),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });
}