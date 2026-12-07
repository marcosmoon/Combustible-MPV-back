using Combustible.Api.Modules.VehicleReference.CatalogImport;

namespace Combustible.Api.Modules.SourceMonitoring.Conuee;

/// <summary>Downloads the configured CONUEE catalog files. Mocked in tests.</summary>
public interface IConueeFileSource
{
    Task<IReadOnlyList<ConueeFile>> GetFilesAsync(CancellationToken cancellationToken);
}