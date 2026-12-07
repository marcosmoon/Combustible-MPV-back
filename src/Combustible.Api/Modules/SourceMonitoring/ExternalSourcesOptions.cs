namespace Combustible.Api.Modules.SourceMonitoring;

public class ExternalSourcesOptions
{
    public const string SectionName = "ExternalSources";

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(5);

    public string UserAgent { get; set; } = "Combustible-Api/1.0";

    public ConueeOptions Conuee { get; set; } = new();

    public CneOptions Cne { get; set; } = new();

    public bool IsDownloadEnabled(string sourceCode) => sourceCode switch
    {
        SourceCodes.Conuee => Conuee.DownloadEnabled,
        SourceCodes.Cne => Cne.DownloadEnabled,
        _ => false,
    };
}

public class CneOptions
{
    public bool DownloadEnabled { get; set; }

    public string PlacesUrl { get; set; } = string.Empty;

    public string PricesUrl { get; set; } = string.Empty;
}

public class ConueeOptions
{
    public bool DownloadEnabled { get; set; }

    public string[] FileUrls { get; set; } = [];
}