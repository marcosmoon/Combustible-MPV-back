using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.StationsAndPrices.PriceImport;

using Microsoft.Extensions.Options;

using Polly.Timeout;

namespace Combustible.Api.Modules.SourceMonitoring.Cne;

public class HttpCneFileSource(IHttpClientFactory httpClientFactory, IOptions<ExternalSourcesOptions> options)
    : ICneFileSource
{
    public const string HttpClientName = "cne";

    public async Task<CneFiles> GetFilesAsync(CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient(HttpClientName);
        var places = await DownloadAsync(client, options.Value.Cne.PlacesUrl, CneFiles.PlacesFileName, cancellationToken);
        var prices = await DownloadAsync(client, options.Value.Cne.PricesUrl, CneFiles.PricesFileName, cancellationToken);
        return new CneFiles(places, prices);
    }

    private static async Task<byte[]> DownloadAsync(HttpClient client, string url, string fileName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new SyncFailedException($"No hay URL de descarga configurada para {fileName}.");
        }

        try
        {
            return await client.GetByteArrayAsync(url, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            var detail = ex.StatusCode is { } status ? $": {(int)status}" : string.Empty;
            throw new SyncFailedException($"No se pudo descargar {fileName}{detail}");
        }
        catch (Exception ex) when (ex is TimeoutRejectedException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new SyncFailedException($"La descarga de {fileName} excedió el tiempo de espera.");
        }
    }
}