using System.Security.Claims;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Combustible.Api.Common.Auth;

/// <summary>Turns <c>resource_access.{api client}.roles</c> of a Keycloak token into .NET roles.</summary>
public class KeycloakRolesClaimsTransformation(IOptions<KeycloakOptions> options) : IClaimsTransformation
{
    public const string ResourceAccessClaim = "resource_access";
    private const string IdentityType = "keycloak-roles";

    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identities.Any(identity => identity.AuthenticationType == IdentityType))
        {
            return Task.FromResult(principal);
        }

        var roles = ReadRoles(principal.FindFirst(ResourceAccessClaim)?.Value, options.Value.Audience);
        if (roles.Count > 0)
        {
            principal.AddIdentity(new ClaimsIdentity(
                roles.Select(role => new Claim(ClaimTypes.Role, role)),
                IdentityType,
                ClaimTypes.Name,
                ClaimTypes.Role));
        }

        return Task.FromResult(principal);
    }

    public static IReadOnlyList<string> ReadRoles(string? resourceAccess, string clientId)
    {
        if (string.IsNullOrWhiteSpace(resourceAccess))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(resourceAccess);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(clientId, out var client)
                || client.ValueKind != JsonValueKind.Object
                || !client.TryGetProperty("roles", out var roles)
                || roles.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return roles.EnumerateArray()
                .Where(role => role.ValueKind == JsonValueKind.String)
                .Select(role => role.GetString()!)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}