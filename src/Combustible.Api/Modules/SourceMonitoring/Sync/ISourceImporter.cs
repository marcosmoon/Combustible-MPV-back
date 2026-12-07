namespace Combustible.Api.Modules.SourceMonitoring.Sync;

/// <summary>Imports one external source. Implementations are resolved by <see cref="SourceCode"/>.</summary>
public interface ISourceImporter
{
    string SourceCode { get; }

    Task<SyncResult> ImportAsync(Guid runId, CancellationToken cancellationToken);
}