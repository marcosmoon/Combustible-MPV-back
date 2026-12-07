namespace Combustible.Api.Modules.SourceMonitoring;

public class ExternalSourcesOptions
{
    public const string SectionName = "ExternalSources";

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(5);

    public string UserAgent { get; set; } = "Combustible-Api/1.0";

    public ConueeOptions Conuee { get; set; } = new();
}

public class ConueeOptions
{
    public bool DownloadEnabled { get; set; }

    public string[] FileUrls { get; set; } = [];
}