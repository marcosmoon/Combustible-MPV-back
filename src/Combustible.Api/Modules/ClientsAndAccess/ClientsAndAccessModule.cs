using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Modules.ClientsAndAccess;

public static class ClientsAndAccessModule
{
    public static IServiceCollection AddClientsAndAccessModule(this IServiceCollection services)
    {
        services.AddOptions<CorporateDirectoryOptions>().BindConfiguration(CorporateDirectoryOptions.SectionName);
        services.AddDbContext<CorporateDbContext>((provider, options) => options.UseSqlServer(
            provider.GetRequiredService<IConfiguration>().GetConnectionString(TarjetasCorporateDirectory.ConnectionStringName)));
        // Without a corporate connection string, the companies listed in configuration are used.
        services.AddScoped<ICorporateDirectory>(provider =>
            string.IsNullOrWhiteSpace(provider.GetRequiredService<IConfiguration>()
                .GetConnectionString(TarjetasCorporateDirectory.ConnectionStringName))
                ? ActivatorUtilities.CreateInstance<ConfiguredCorporateDirectory>(provider)
                : ActivatorUtilities.CreateInstance<TarjetasCorporateDirectory>(provider));
        services.AddScoped<ClientService>();
        services.AddScoped<CompanySettingsService>();
        services.AddOptions<KeycloakAdminOptions>().BindConfiguration(KeycloakAdminOptions.SectionName);
        // No retries: creating a user is not idempotent.
        services.AddHttpClient<IIdentityProviderAdmin, KeycloakAdminClient>(http => http.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<CompanyUserService>();
        services.AddScoped<ReportPeriodService>();
        return services;
    }
}