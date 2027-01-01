using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Auth;

using Microsoft.Extensions.Options;

namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

public class KeycloakAdminOptions
{
    public const string SectionName = "Keycloak:Admin";

    /// <summary>Keycloak base URL, e.g. <c>http://localhost:8080</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string Realm { get; set; } = "combustible";

    /// <summary>Confidential client with a service account that has <c>manage-users</c>.</summary>
    public string ClientId { get; set; } = "combustible-admin";

    /// <summary>Kept in user secrets / the hosting secret store, never in Git.</summary>
    public string ClientSecret { get; set; } = string.Empty;
}

/// <summary>Creates and disables users through the Keycloak Admin REST API with a service account.</summary>
public class KeycloakAdminClient(
    HttpClient http,
    IOptions<KeycloakAdminOptions> adminOptions,
    IOptions<KeycloakOptions> keycloakOptions,
    ILogger<KeycloakAdminClient> logger) : IIdentityProviderAdmin
{
    private const string Unavailable = "No se pudo comunicar con Keycloak.";

    private KeycloakAdminOptions Options => adminOptions.Value;

    private string AdminUrl => $"{Options.BaseUrl.TrimEnd('/')}/admin/realms/{Uri.EscapeDataString(Options.Realm)}";

    public Task<IdentityUserCreation> CreateDispatcherAsync(NewIdentityUser user, CancellationToken cancellationToken) =>
        CreateUserAsync(user, Roles.Dispatcher, cancellationToken);

    public Task<IdentityUserCreation> CreateDriverAsync(NewIdentityUser user, CancellationToken cancellationToken) =>
        CreateUserAsync(user, Roles.Driver, cancellationToken);

    public async Task DeleteUserAsync(string externalUserId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = await AuthorizedAsync(
                HttpMethod.Delete,
                $"{AdminUrl}/users/{Uri.EscapeDataString(externalUserId)}",
                cancellationToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return;
            }

            await EnsureSuccessAsync(response, "borrar el usuario", cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
    }

    private async Task<IdentityUserCreation> CreateUserAsync(NewIdentityUser user, string roleName, CancellationToken cancellationToken)
    {
        try
        {
            using var request = await AuthorizedAsync(HttpMethod.Post, $"{AdminUrl}/users", cancellationToken);
            request.Content = JsonContent.Create(new
            {
                username = user.Email,
                email = user.Email,
                firstName = user.FirstName,
                lastName = user.LastName,
                enabled = true,
                emailVerified = false,
                requiredActions = new[] { "UPDATE_PASSWORD" },
                credentials = new[] { new { type = "password", value = user.TemporaryPassword, temporary = true } },
            });
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                return IdentityUserCreation.EmailTaken();
            }

            await EnsureSuccessAsync(response, "crear el usuario", cancellationToken);
            var userId = response.Headers.Location?.Segments.LastOrDefault()?.Trim('/');
            if (string.IsNullOrEmpty(userId))
            {
                throw new IdentityProviderUnavailableException("Keycloak no regresó el id del usuario creado.");
            }

            try
            {
                await AssignRoleAsync(userId, roleName, cancellationToken);
            }
            catch
            {
                await DeleteUserQuietlyAsync(userId);
                throw;
            }

            return IdentityUserCreation.Created(userId);
        }
        catch (HttpRequestException ex)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
    }

    public async Task DisableUserAsync(string externalUserId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = await AuthorizedAsync(
                HttpMethod.Put,
                $"{AdminUrl}/users/{Uri.EscapeDataString(externalUserId)}",
                cancellationToken);
            request.Content = JsonContent.Create(new { enabled = false });
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return;
            }

            await EnsureSuccessAsync(response, "deshabilitar el usuario", cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IdentityProviderUnavailableException(Unavailable, ex);
        }
    }

    private async Task AssignRoleAsync(string userId, string roleName, CancellationToken cancellationToken)
    {
        var apiClientId = keycloakOptions.Value.Audience;
        using var clientsRequest = await AuthorizedAsync(
            HttpMethod.Get,
            $"{AdminUrl}/clients?clientId={Uri.EscapeDataString(apiClientId)}",
            cancellationToken);
        using var clientsResponse = await http.SendAsync(clientsRequest, cancellationToken);
        await EnsureSuccessAsync(clientsResponse, "buscar el cliente de la API", cancellationToken);
        var clients = await clientsResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var clientUuid = clients.ValueKind == JsonValueKind.Array && clients.GetArrayLength() > 0
            ? clients[0].GetProperty("id").GetString()
            : null;
        if (clientUuid is null)
        {
            throw new IdentityProviderUnavailableException($"No existe el cliente '{apiClientId}' en Keycloak.");
        }

        var clientUrl = $"{AdminUrl}/clients/{Uri.EscapeDataString(clientUuid)}";
        using var roleRequest = await AuthorizedAsync(
            HttpMethod.Get,
            $"{clientUrl}/roles/{Uri.EscapeDataString(roleName)}",
            cancellationToken);
        using var roleResponse = await http.SendAsync(roleRequest, cancellationToken);
        await EnsureSuccessAsync(roleResponse, $"leer el rol {roleName}", cancellationToken);
        var role = await roleResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

        using var mappingRequest = await AuthorizedAsync(
            HttpMethod.Post,
            $"{AdminUrl}/users/{Uri.EscapeDataString(userId)}/role-mappings/clients/{Uri.EscapeDataString(clientUuid)}",
            cancellationToken);
        mappingRequest.Content = JsonContent.Create(new[] { role });
        using var mappingResponse = await http.SendAsync(mappingRequest, cancellationToken);
        await EnsureSuccessAsync(mappingResponse, $"asignar el rol {roleName}", cancellationToken);
    }

    private async Task DeleteUserQuietlyAsync(string userId)
    {
        try
        {
            using var request = await AuthorizedAsync(
                HttpMethod.Delete,
                $"{AdminUrl}/users/{Uri.EscapeDataString(userId)}",
                CancellationToken.None);
            using var response = await http.SendAsync(request, CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IdentityProviderUnavailableException)
        {
            logger.LogWarning(ex, "Could not delete Keycloak user {UserId} after a failed role assignment.", userId);
        }
    }

    private async Task<HttpRequestMessage> AuthorizedAsync(HttpMethod method, string url, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(cancellationToken));
        return request;
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Options.BaseUrl) || string.IsNullOrWhiteSpace(Options.ClientSecret))
        {
            throw new IdentityProviderUnavailableException(
                "Falta configurar Keycloak:Admin:BaseUrl o Keycloak:Admin:ClientSecret.");
        }

        using var response = await http.PostAsync(
            $"{Options.BaseUrl.TrimEnd('/')}/realms/{Uri.EscapeDataString(Options.Realm)}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = Options.ClientId,
                ["client_secret"] = Options.ClientSecret,
            }),
            cancellationToken);
        await EnsureSuccessAsync(response, "obtener el token de servicio", cancellationToken);
        var token = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return token.GetProperty("access_token").GetString()
            ?? throw new IdentityProviderUnavailableException("Keycloak no regresó un token de servicio.");
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response, string action, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        logger.LogError(
            "Keycloak failed to {Action}: {StatusCode} {Body}",
            action,
            (int)response.StatusCode,
            body);
        throw new IdentityProviderUnavailableException($"Keycloak no pudo {action} ({(int)response.StatusCode}).");
    }
}