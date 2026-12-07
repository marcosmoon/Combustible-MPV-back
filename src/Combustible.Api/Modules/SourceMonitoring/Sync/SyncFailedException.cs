namespace Combustible.Api.Modules.SourceMonitoring.Sync;

/// <summary>A failure whose message is safe to show to users as the run's error message.</summary>
public class SyncFailedException(string message) : Exception(message);