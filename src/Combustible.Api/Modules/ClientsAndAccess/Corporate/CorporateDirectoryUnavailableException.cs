namespace Combustible.Api.Modules.ClientsAndAccess.Corporate;

/// <summary>The corporate source could not be queried.</summary>
public sealed class CorporateDirectoryUnavailableException(Exception? innerException = null)
    : Exception("The corporate directory is unavailable.", innerException);