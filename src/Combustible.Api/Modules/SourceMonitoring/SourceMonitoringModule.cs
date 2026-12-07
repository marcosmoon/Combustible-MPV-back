using Combustible.Api.Modules.SourceMonitoring.Cne;
using Combustible.Api.Modules.SourceMonitoring.Conuee;
using Combustible.Api.Modules.SourceMonitoring.Sync;

using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

using Polly;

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
        services.AddHttpClient(HttpCneFileSource.HttpClientName, (provider, client) =>
            {
                var options = provider.GetRequiredService<IOptions<ExternalSourcesOptions>>().Value;
                client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);

                // Overall guard; each attempt has its own timeout below.
                client.Timeout = TimeSpan.FromMinutes(5);
            })
            .AddResilienceHandler(HttpCneFileSource.HttpClientName, pipeline => pipeline
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 3,
                    Delay = TimeSpan.FromSeconds(2),
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = false,
                })
                .AddTimeout(TimeSpan.FromSeconds(60)));
        services.AddScoped<SyncRequests>();
        services.AddScoped<SyncScheduler>();
        services.AddScoped<ICneFileSource, HttpCneFileSource>();
        services.AddScoped<ISourceImporter, CneSourceImporter>();
        services.AddScoped<IConueeFileSource, HttpConueeFileSource>();
        services.AddScoped<ISourceImporter, ConueeSourceImporter>();
        services.AddScoped<SyncRunProcessor>();
        services.AddHostedService<SyncWorker>();
        return services;
    }
}