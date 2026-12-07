using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.SourceMonitoring.Conuee;

public class HttpConueeFileSource(IHttpClientFactory httpClientFactory, IOptions<ExternalSourcesOptions> options)
    : IConueeFileSource
{
    public const string HttpClientName = "conuee";

    public async Task<IReadOnlyList<ConueeFile>> GetFilesAsync(CancellationToken cancellationToken)
    {
        var urls = options.Value.Conuee.FileUrls;
        if (urls.Length == 0)
        {
            throw new SyncFailedException("No hay URLs de descarga configuradas.");
        }

        using var client = httpClientFactory.CreateClient(HttpClientName);
        var files = new List<ConueeFile>();
        foreach (var url in urls)
        {
            files.Add(new ConueeFile(Path.GetFileName(new Uri(url).AbsolutePath), url, await DownloadAsync(client, url, cancellationToken)));
        }

        return files;
    }

    private static async Task<byte[]> DownloadAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        try
        {
            return await client.GetByteArrayAsync(url, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            var detail = ex.StatusCode is { } status ? $": {(int)status}" : string.Empty;
            throw new SyncFailedException($"No se pudo descargar el archivo{detail}");
        }
    }
}