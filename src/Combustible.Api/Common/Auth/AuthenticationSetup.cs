using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Combustible.Api.Common.Auth;

public static class AuthenticationSetup
{
    public static IServiceCollection AddKeycloakAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var keycloak = configuration.GetSection(KeycloakOptions.SectionName).Get<KeycloakOptions>() ?? new KeycloakOptions();
        services.AddOptions<KeycloakOptions>().BindConfiguration(KeycloakOptions.SectionName);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = keycloak.Authority;
                options.Audience = keycloak.Audience;
                options.RequireHttpsMetadata = keycloak.RequireHttpsMetadata;
                // Keep the token claim names ("sub", "preferred_username") as Keycloak sends them.
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "preferred_username";
            });

        services.AddTransient<IClaimsTransformation, KeycloakRolesClaimsTransformation>();

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Superadmin, policy => policy.RequireRole(Roles.Superadmin))
            .AddPolicy(Policies.CompanyScoped, policy => policy.RequireRole(Roles.Superadmin, Roles.Dispatcher))
            .AddPolicy(Policies.Driver, policy => policy.RequireRole(Roles.Driver));

        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<CurrentCompany>();
        services.AddScoped<CompanyScope>();
        return services;
    }
}