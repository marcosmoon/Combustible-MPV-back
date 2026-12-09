namespace Combustible.Api.Common.Auth;

public class KeycloakOptions
{
    public const string SectionName = "Keycloak";

    /// <summary>Realm URL, e.g. <c>http://localhost:8080/realms/combustible</c>.</summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>Client id of the API: expected audience and owner of the roles.</summary>
    public string Audience { get; set; } = "combustible-api";

    public bool RequireHttpsMetadata { get; set; } = true;
}