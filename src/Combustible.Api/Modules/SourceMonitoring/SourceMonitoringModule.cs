using Combustible.Api.Modules.SourceMonitoring.Conuee;
using Combustible.Api.Modules.SourceMonitoring.Sync;

using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring;

public static class SourceMonitoringModule
{
    public static IServiceCollection AddSourceMonitoringModule(this IServiceCollection services)
    {
        services.AddOptions<ExternalSourcesOptions>().BindConfiguration(ExternalSourcesOptions.SectionName);
        services.AddHttpClient(HttpConueeFileSource.HttpClientName, (provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<ExternalSourcesOptions>>().Value;
            client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        });
        services.AddScoped<SyncRequests>();
        services.AddScoped<IConueeFileSource, HttpConueeFileSource>();
        services.AddScoped<ISourceImporter, ConueeSourceImporter>();
        services.AddScoped<SyncRunProcessor>();
        services.AddHostedService<SyncWorker>();
        return services;
    }
}