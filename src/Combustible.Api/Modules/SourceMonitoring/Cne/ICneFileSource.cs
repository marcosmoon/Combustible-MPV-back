using Combustible.Api.Modules.StationsAndPrices.PriceImport;

namespace Combustible.Api.Modules.SourceMonitoring.Cne;

/// <summary>Downloads the CNE publications. Mocked in tests.</summary>
public interface ICneFileSource
{
    Task<CneFiles> GetFilesAsync(CancellationToken cancellationToken);
}