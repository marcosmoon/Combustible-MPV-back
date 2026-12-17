using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Routes;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Routes;

[Collection(IntegrationCollection.Name)]
public class RoutesTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private HttpClient superadmin = null!;
    private ClientResponse companyA = null!;
    private ClientResponse companyB = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_ReturnsCreated_AndTheRouteIsBornActive()
    {
        var response = await CreateAsync(companyA.Id, "  Norte  ", "Monterrey", "Saltillo", 85.456m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var route = await ReadAsync<RouteResponse>(response);
        Assert.Equal(("Norte", "Monterrey", "Saltillo", 85.46m, true), (route.Name, route.Origin, route.Destination, route.DistanceKm, route.Active));
        Assert.Equal($"/api/routes/{route.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_WithMissingData_ReturnsSpanishFieldErrors()
    {
        var response = await SendAsync(superadmin, HttpMethod.Post, "/api/routes", companyA.Id, new { });

        var errors = await ErrorsAsync(response);
        Assert.Equal(["destination", "distanceKm", "name", "origin"], errors.Keys.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(0.004)]
    [InlineData(100000)]
    public async Task Create_WithAnInvalidDistance_ReturnsAnError(double distance)
    {
        var response = await CreateAsync(companyA.Id, "Norte", "Monterrey", "Saltillo", (decimal)distance);

        Assert.Equal(["distanceKm"], (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Create_WithTooLongText_ReturnsFieldErrors()
    {
        var response = await CreateAsync(companyA.Id, new string('N', 101), new string('O', 151), new string('D', 151), 10m);

        Assert.Equal(["destination", "name", "origin"], (await ErrorsAsync(response)).Keys.Order());
    }

    [Fact]
    public async Task Create_DuplicateNameInTheSameCompany_ReturnsANameError_IgnoringCase()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "  nORTE "));

        Assert.Equal(RouteService.DuplicateNameMessage, Assert.Single(errors["name"]));
    }

    [Fact]
    public async Task Create_SameNameInAnotherCompany_IsAllowed()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();

        var response = await CreateAsync(companyB.Id, "Norte");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task List_SearchesByNameOriginAndDestination_OrderedByName_AndPaginates()
    {
        (await CreateAsync(companyA.Id, "Charlie", "Puebla", "Veracruz")).EnsureSuccessStatusCode();
        (await CreateAsync(companyA.Id, "Alpha", "Monterrey", "Saltillo")).EnsureSuccessStatusCode();
        (await CreateAsync(companyA.Id, "Bravo", "Toluca", "Monterrey")).EnsureSuccessStatusCode();

        var all = await ListAsync(companyA.Id, "?pageSize=2&page=1");
        var second = await ListAsync(companyA.Id, "?pageSize=2&page=2");
        var byPlace = await ListAsync(companyA.Id, "?search=monterrey");
        var byName = await ListAsync(companyA.Id, "?search=char");

        Assert.Equal(["Alpha", "Bravo"], all.Items.Select(r => r.Name));
        Assert.Equal(3, all.Total);
        Assert.Equal(["Charlie"], second.Items.Select(r => r.Name));
        Assert.Equal(["Alpha", "Bravo"], byPlace.Items.Select(r => r.Name));
        Assert.Equal(["Charlie"], byName.Items.Select(r => r.Name));
    }

    [Fact]
    public async Task Get_FromAnotherCompany_ReturnsNotFound_AndListIsIsolated()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var own = await SendAsync(superadmin, HttpMethod.Get, $"/api/routes/{route.Id}", companyA.Id);
        var foreign = await SendAsync(superadmin, HttpMethod.Get, $"/api/routes/{route.Id}", companyB.Id);
        var listB = await ListAsync(companyB.Id, string.Empty);
        var listA = await ListAsync(companyA.Id, string.Empty);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(listB.Items);
        Assert.Equal(route.Id, Assert.Single(listA.Items).Id);
    }

    [Fact]
    public async Task Update_ChangesTheData_AndKeepsItsOwnNameAllowed()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, new { name = "NORTE", origin = "Puebla", destination = "Toluca", distanceKm = 120.5m });

        var updated = await ReadAsync<RouteResponse>(response);
        Assert.Equal(("NORTE", "Puebla", "Toluca", 120.5m), (updated.Name, updated.Origin, updated.Destination, updated.DistanceKm));
    }

    [Fact]
    public async Task Update_ToTheNameOfAnotherRoute_ReturnsANameError()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();
        var other = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Sur"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{other.Id}", companyA.Id, new { name = "norte", origin = "A", destination = "B", distanceKm = 10m });

        Assert.Contains("name", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Update_WithInvalidData_ReturnsFieldErrors()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, new { name = "", origin = "A", destination = "B", distanceKm = 0m });

        Assert.Equal(["distanceKm", "name"], (await ErrorsAsync(response)).Keys.Order());
    }

    [Fact]
    public async Task Update_OfAnotherCompany_ReturnsNotFound()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}", companyB.Id, new { name = "X", origin = "A", destination = "B", distanceKm = 10m });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_DeactivatesAndReactivates()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var off = await ReadAsync<RouteResponse>(await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { active = false }));
        var on = await ReadAsync<RouteResponse>(await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { active = true }));

        Assert.False(off.Active);
        Assert.True(on.Active);
    }

    [Fact]
    public async Task SetStatus_WithoutTheStatus_ReturnsAnError()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { });

        Assert.Contains("active", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task SetStatus_OfAnotherCompany_ReturnsNotFound()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(superadmin, HttpMethod.Put, $"/api/routes/{route.Id}/status", companyB.Id, new { active = false });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private Task<HttpResponseMessage> CreateAsync(
        Guid companyId,
        string name,
        string origin = "Monterrey",
        string destination = "Saltillo",
        decimal distanceKm = 85m) =>
        SendAsync(superadmin, HttpMethod.Post, "/api/routes", companyId, new { name, origin, destination, distanceKm });

    private async Task<PagedResponse<RouteResponse>> ListAsync(Guid companyId, string query) =>
        await ReadAsync<PagedResponse<RouteResponse>>(await SendAsync(superadmin, HttpMethod.Get, $"/api/routes{query}", companyId));

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, Guid companyId, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(CurrentCompany.HeaderName, companyId.ToString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        var response = await superadmin.PostAsJsonAsync("/api/clients", new { externalId });
        return await ReadAsync<ClientResponse>(response);
    }
}