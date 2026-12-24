namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

/// <summary>Countries whose catalogs and rules are loaded. A company of any other country cannot be activated.</summary>
public static class SupportedCountries
{
    public const string Mexico = "MX";

    public static bool IsSupported(string countryCode) =>
        string.Equals(countryCode, Mexico, StringComparison.OrdinalIgnoreCase);
}