using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Locations;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Locations;

[Collection(IntegrationCollection.Name)]
public class LocationsTests(ApiFactory factory) : IAsyncLifetime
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
    public async Task Create_ReturnsCreated_TrimsTextAndIsBornActive()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/locations", companyA.Id, new { name = "  Planta Norte ", state = " Nuevo León ", municipality = "  ", address = "Av. 1" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var location = await ReadAsync<LocationResponse>(response);
        Assert.Equal(("Planta Norte", "Nuevo León", null, "Av. 1", true), (location.Name, location.State, location.Municipality, location.Address, location.Active));
        Assert.Equal($"/api/locations/{location.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_WithoutName_OrTooLongText_ReturnsFieldErrors()
    {
        var missing = await ErrorsAsync(await SendAsync(HttpMethod.Post, "/api/locations", companyA.Id, new { }));
        var tooLong = await ErrorsAsync(await CreateAsync(companyA.Id, new string('N', 151), new string('E', 101), new string('M', 101), new string('A', 251)));

        Assert.Equal(["name"], missing.Keys);
        Assert.Equal(["address", "municipality", "name", "state"], tooLong.Keys.Order());
    }

    [Fact]
    public async Task Create_DuplicateNameInTheSameCompany_ReturnsANameError_IgnoringCase()
    {
        (await CreateAsync(companyA.Id, "Planta")).EnsureSuccessStatusCode();

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "  pLANTA "));

        Assert.Equal(LocationService.DuplicateNameMessage, Assert.Single(errors["name"]));
    }

    [Fact]
    public async Task Create_SameNameInAnotherCompany_IsAllowed()
    {
        (await CreateAsync(companyA.Id, "Planta")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(companyB.Id, "Planta")).StatusCode);
    }

    [Fact]
    public async Task List_SearchesActiveOnly_OrderedByName_AndPaginates()
    {
        (await CreateAsync(companyA.Id, "Charlie", "Puebla")).EnsureSuccessStatusCode();
        var alpha = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Alpha", "Jalisco"));
        (await CreateAsync(companyA.Id, "Bravo", "Puebla")).EnsureSuccessStatusCode();
        await SendAsync(HttpMethod.Put, $"/api/locations/{alpha.Id}/status", companyA.Id, new { active = false });

        var all = await ListAsync(companyA.Id, "?pageSize=2&page=1");
        var second = await ListAsync(companyA.Id, "?pageSize=2&page=2");
        var active = await ListAsync(companyA.Id, "?activeOnly=true");
        var byName = await ListAsync(companyA.Id, "?search=char");
        var byState = await ListAsync(companyA.Id, "?search=puebla");

        Assert.Equal(["Alpha", "Bravo"], all.Items.Select(l => l.Name));
        Assert.Equal(3, all.Total);
        Assert.Equal(["Charlie"], second.Items.Select(l => l.Name));
        Assert.Equal(["Bravo", "Charlie"], active.Items.Select(l => l.Name));
        Assert.Equal(["Charlie"], byName.Items.Select(l => l.Name));
        Assert.Equal(["Bravo", "Charlie"], byState.Items.Select(l => l.Name));
    }

    [Fact]
    public async Task Get_FromAnotherCompany_ReturnsNotFound_AndListIsIsolated()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var own = await SendAsync(HttpMethod.Get, $"/api/locations/{location.Id}", companyA.Id);
        var foreign = await SendAsync(HttpMethod.Get, $"/api/locations/{location.Id}", companyB.Id);
        var listB = await ListAsync(companyB.Id, string.Empty);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(listB.Items);
    }

    [Fact]
    public async Task Update_ChangesTheData_AndKeepsItsOwnNameAllowed()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var response = await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}", companyA.Id, new { name = "PLANTA", state = "Jalisco", address = "Calle 2" });

        var updated = await ReadAsync<LocationResponse>(response);
        Assert.Equal(("PLANTA", "Jalisco", null, "Calle 2"), (updated.Name, updated.State, updated.Municipality, updated.Address));
    }

    [Fact]
    public async Task Update_ToTheNameOfAnotherLocation_ReturnsANameError()
    {
        (await CreateAsync(companyA.Id, "Planta")).EnsureSuccessStatusCode();
        var other = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Bodega"));

        var response = await SendAsync(HttpMethod.Put, $"/api/locations/{other.Id}", companyA.Id, new { name = "planta" });

        Assert.Contains("name", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Update_OfAnotherCompany_ReturnsNotFound()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var response = await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}", companyB.Id, new { name = "X" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_DeactivatesAndReactivates()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var off = await ReadAsync<LocationResponse>(await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}/status", companyA.Id, new { active = false }));
        var on = await ReadAsync<LocationResponse>(await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}/status", companyA.Id, new { active = true }));

        Assert.False(off.Active);
        Assert.True(on.Active);
    }

    [Fact]
    public async Task SetStatus_WithoutTheStatus_ReturnsAnError()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var response = await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}/status", companyA.Id, new { });

        Assert.Contains("active", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task SetStatus_OfAnotherCompany_ReturnsNotFound()
    {
        var location = await ReadAsync<LocationResponse>(await CreateAsync(companyA.Id, "Planta"));

        var response = await SendAsync(HttpMethod.Put, $"/api/locations/{location.Id}/status", companyB.Id, new { active = false });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private Task<HttpResponseMessage> CreateAsync(Guid companyId, string name, string? state = null, string? municipality = null, string? address = null) =>
        SendAsync(HttpMethod.Post, "/api/locations", companyId, new { name, state, municipality, address });

    private async Task<PagedResponse<LocationResponse>> ListAsync(Guid companyId, string query) =>
        await ReadAsync<PagedResponse<LocationResponse>>(await SendAsync(HttpMethod.Get, $"/api/locations{query}", companyId));

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Guid companyId, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(CurrentCompany.HeaderName, companyId.ToString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return superadmin.SendAsync(request);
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