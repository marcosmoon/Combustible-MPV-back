using System.Net;
using System.Net.Http.Json;

using Combustible.Api.Common.Auth;

namespace Combustible.Api.IntegrationTests;

/// <summary>Global catalogs and external sources are for the superadmin; the dispatcher only reads what capture needs.</summary>
[Collection(IntegrationCollection.Name)]
public class RolePermissionsTests(ApiFactory factory)
{
    private static readonly Guid AnyId = Guid.NewGuid();

    public static TheoryData<string, string> SuperadminOnly => new()
    {
        { "GET", "/api/external-sources" },
        { "POST", "/api/external-sources/cne/sync" },
        { "POST", "/api/external-sources/conuee/uploads" },
        { "GET", "/api/conuee-catalog" },
        { "GET", "/api/conuee-catalog/versions" },
        { "GET", "/api/reference-prices" },
        { "GET", "/api/states" },
        { "GET", $"/api/fuel-stations/{AnyId}" },
        { "GET", $"/api/fuel-stations/{AnyId}/prices" },
        { "POST", "/api/fuel-stations" },
        { "POST", "/api/vehicle-models" },
        { "POST", "/api/vehicle-models/from-conuee" },
        { "PUT", $"/api/vehicle-models/{AnyId}" },
    };

    public static TheoryData<string> DispatcherReads => new()
    {
        "/api/fuel-types",
        "/api/fuel-stations",
        "/api/vehicle-models",
    };

    [Theory]
    [MemberData(nameof(SuperadminOnly))]
    public async Task Dispatcher_IsForbiddenInSuperadminEndpoints(string method, string url)
    {
        using var client = factory.CreateDispatcherClient("dispatcher-permissions");

        var response = await client.SendAsync(BuildRequest(method, url));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(SuperadminOnly))]
    public async Task UserWithoutFuelRole_IsForbiddenInSuperadminEndpoints(string method, string url)
    {
        using var client = WithoutFuelRole();

        var response = await client.SendAsync(BuildRequest(method, url));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(DispatcherReads))]
    public async Task Dispatcher_CanReadWhatCaptureNeeds(string url)
    {
        using var client = factory.CreateDispatcherClient("dispatcher-permissions");

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(DispatcherReads))]
    public async Task UserWithoutFuelRole_CannotReadCatalogs(string url)
    {
        using var client = WithoutFuelRole();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Superadmin_CanReadTheCatalogs()
    {
        var response = await factory.CreateClient().GetAsync("/api/external-sources");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage BuildRequest(string method, string url) =>
        new(new HttpMethod(method), url)
        {
            Content = url.EndsWith("/uploads", StringComparison.Ordinal)
                ? new MultipartFormDataContent()
                : JsonContent.Create(new { }),
        };

    private HttpClient WithoutFuelRole()
    {
        var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, "some-other-role");
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "no-fuel-role");
        return client;
    }
}