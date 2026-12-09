using System.Security.Claims;

using Combustible.Api.Common.Auth;

using Microsoft.Extensions.Options;

namespace Combustible.Api.Tests.Common.Auth;

public class KeycloakRolesClaimsTransformationTests
{
    [Fact]
    public async Task TransformAsync_MapsTheApiClientRolesOnly()
    {
        var principal = Principal("""
            {"combustible-api":{"roles":["fuel-superadmin"]},"otro-sistema":{"roles":["admin"]}}
            """);

        var result = await Transformation().TransformAsync(principal);

        Assert.True(result.IsInRole(Roles.Superadmin));
        Assert.False(result.IsInRole("admin"));
    }

    [Fact]
    public async Task TransformAsync_RunTwice_DoesNotDuplicateRoles()
    {
        var principal = Principal("""{"combustible-api":{"roles":["fuel-dispatcher"]}}""");
        var transformation = Transformation();

        await transformation.TransformAsync(principal);
        var result = await transformation.TransformAsync(principal);

        Assert.Single(result.FindAll(ClaimTypes.Role));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-json")]
    [InlineData("""{"combustible-api":{"roles":"fuel-superadmin"}}""")]
    [InlineData("""{"otro-sistema":{"roles":["fuel-superadmin"]}}""")]
    public void ReadRoles_WithoutApiRoles_ReturnsEmpty(string? resourceAccess)
    {
        Assert.Empty(KeycloakRolesClaimsTransformation.ReadRoles(resourceAccess, "combustible-api"));
    }

    private static KeycloakRolesClaimsTransformation Transformation() =>
        new(Options.Create(new KeycloakOptions { Audience = "combustible-api" }));

    private static ClaimsPrincipal Principal(string resourceAccess) =>
        new(new ClaimsIdentity([new Claim(KeycloakRolesClaimsTransformation.ResourceAccessClaim, resourceAccess)], "jwt"));
}