using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Auth;
using Combustible.Api.Common.Paging;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.Routes;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Routes;

[Collection(IntegrationCollection.Name)]
public class RoutesTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private HttpClient superadmin = null!;
    private ClientResponse companyA = null!;
    private ClientResponse companyB = null!;
    private readonly Dictionary<Guid, Guid> monterrey = [];
    private readonly Dictionary<Guid, Guid> saltillo = [];

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        await factory.ResetClientDataAsync();
        superadmin = factory.CreateClient();
        companyA = await ActivateAsync("empresa-a", "Empresa A");
        companyB = await ActivateAsync("empresa-b", "Empresa B");
        foreach (var company in new[] { companyA, companyB })
        {
            monterrey[company.Id] = await CreateLocationAsync(company.Id, "Monterrey");
            saltillo[company.Id] = await CreateLocationAsync(company.Id, "Saltillo");
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_ReturnsCreated_AndTheRouteIsBornActive()
    {
        var response = await CreateAsync(companyA.Id, "  Norte  ", 85.456m, minutes: 90);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var route = await ReadAsync<RouteResponse>(response);
        Assert.Equal(("Norte", monterrey[companyA.Id], "Monterrey", saltillo[companyA.Id], "Saltillo", 85.46m, 90, true),
            (route.Name, route.OriginId, route.OriginName, route.DestinationId, route.DestinationName, route.DistanceKm, route.EstimatedMinutes, route.Active));
        Assert.Equal($"/api/routes/{route.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_WithoutName_UsesOriginAndDestinationNames()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, name: null));

        Assert.Equal("Monterrey → Saltillo", route.Name);
        Assert.Null(route.EstimatedMinutes);
    }

    [Fact]
    public async Task Create_WithoutName_TruncatesTheGeneratedNameTo100Characters()
    {
        var longOrigin = await CreateLocationAsync(companyA.Id, new string('O', 150));
        var longDestination = await CreateLocationAsync(companyA.Id, new string('D', 150));

        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, name: " ", originId: longOrigin, destinationId: longDestination));

        Assert.Equal(100, route.Name.Length);
        Assert.StartsWith("OOOO", route.Name);
    }

    [Fact]
    public async Task Create_WithMissingData_ReturnsSpanishFieldErrors()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/routes", companyA.Id, new { });

        var errors = await ErrorsAsync(response);
        Assert.Equal(["destinationId", "distanceKm", "originId"], errors.Keys.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(0.004)]
    [InlineData(100000)]
    public async Task Create_WithAnInvalidDistance_ReturnsAnError(double distance)
    {
        var response = await CreateAsync(companyA.Id, "Norte", (decimal)distance);

        Assert.Equal(["distanceKm"], (await ErrorsAsync(response)).Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(14401)]
    public async Task Create_WithInvalidEstimatedMinutes_ReturnsAnError(int minutes)
    {
        var response = await CreateAsync(companyA.Id, "Norte", minutes: minutes);

        Assert.Equal(["estimatedMinutes"], (await ErrorsAsync(response)).Keys);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14400)]
    public async Task Create_WithEstimatedMinutesAtTheBounds_IsAccepted(int minutes)
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte", minutes: minutes));

        Assert.Equal(minutes, route.EstimatedMinutes);
    }

    [Fact]
    public async Task Create_WithATooLongName_ReturnsAFieldError()
    {
        var response = await CreateAsync(companyA.Id, new string('N', 101));

        Assert.Equal(["name"], (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Create_DuplicateNameInTheSameCompany_ReturnsANameError_IgnoringCase()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "  nORTE ", originId: saltillo[companyA.Id], destinationId: monterrey[companyA.Id]));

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
    public async Task Create_WithTheSameOriginAndDestination_ReturnsADestinationError()
    {
        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "Norte", originId: monterrey[companyA.Id], destinationId: monterrey[companyA.Id]));

        Assert.Equal(["destinationId"], errors.Keys);
        Assert.Equal("El origen y el destino no pueden ser iguales.", Assert.Single(errors["destinationId"]));
    }

    [Fact]
    public async Task Create_WithADuplicatePair_ReturnsADestinationError_EvenWithAnotherName()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "Otra"));

        Assert.Equal(RouteService.DuplicatePairMessage, Assert.Single(errors["destinationId"]));
    }

    [Fact]
    public async Task Create_WithTheReversePair_IsAllowed()
    {
        (await CreateAsync(companyA.Id, "Ida")).EnsureSuccessStatusCode();

        var response = await CreateAsync(companyA.Id, "Vuelta", originId: saltillo[companyA.Id], destinationId: monterrey[companyA.Id]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithAnInactiveLocation_ReturnsAFieldError()
    {
        await SendAsync(HttpMethod.Put, $"/api/locations/{saltillo[companyA.Id]}/status", companyA.Id, new { active = false });

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "Norte"));

        Assert.Equal(["destinationId"], errors.Keys);
        Assert.Equal(RouteService.InactiveLocationMessage, Assert.Single(errors["destinationId"]));
    }

    [Fact]
    public async Task Create_WithNonexistentOrOtherCompanyLocations_ReturnsFieldErrors()
    {
        var response = await CreateAsync(companyA.Id, "Norte", originId: Guid.NewGuid(), destinationId: monterrey[companyB.Id]);

        var errors = await ErrorsAsync(response);
        Assert.Equal(["destinationId", "originId"], errors.Keys.Order());
        Assert.Equal(RouteService.MissingLocationMessage, Assert.Single(errors["originId"]));
        Assert.Equal(RouteService.MissingLocationMessage, Assert.Single(errors["destinationId"]));
    }

    [Fact]
    public async Task List_SearchesByNameAndLocationNames_OrderedByName_AndPaginates()
    {
        var puebla = await CreateLocationAsync(companyA.Id, "Puebla");
        var veracruz = await CreateLocationAsync(companyA.Id, "Veracruz");
        var toluca = await CreateLocationAsync(companyA.Id, "Toluca");
        (await CreateAsync(companyA.Id, "Charlie", originId: puebla, destinationId: veracruz)).EnsureSuccessStatusCode();
        (await CreateAsync(companyA.Id, "Alpha")).EnsureSuccessStatusCode();
        (await CreateAsync(companyA.Id, "Bravo", originId: toluca, destinationId: monterrey[companyA.Id])).EnsureSuccessStatusCode();

        var all = await ListAsync(companyA.Id, "?pageSize=2&page=1");
        var second = await ListAsync(companyA.Id, "?pageSize=2&page=2");
        var byPlace = await ListAsync(companyA.Id, "?search=monterrey");
        var byDestination = await ListAsync(companyA.Id, "?search=veracr");
        var byName = await ListAsync(companyA.Id, "?search=char");

        Assert.Equal(["Alpha", "Bravo"], all.Items.Select(r => r.Name));
        Assert.Equal(3, all.Total);
        Assert.Equal(["Charlie"], second.Items.Select(r => r.Name));
        Assert.Equal(["Alpha", "Bravo"], byPlace.Items.Select(r => r.Name));
        Assert.Equal(["Charlie"], byDestination.Items.Select(r => r.Name));
        Assert.Equal(["Charlie"], byName.Items.Select(r => r.Name));
    }

    [Fact]
    public async Task Get_FromAnotherCompany_ReturnsNotFound_AndListIsIsolated()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var own = await SendAsync(HttpMethod.Get, $"/api/routes/{route.Id}", companyA.Id);
        var foreign = await SendAsync(HttpMethod.Get, $"/api/routes/{route.Id}", companyB.Id);
        var listB = await ListAsync(companyB.Id, string.Empty);
        var listA = await ListAsync(companyA.Id, string.Empty);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Empty(listB.Items);
        Assert.Equal(route.Id, Assert.Single(listA.Items).Id);
    }

    [Fact]
    public async Task Update_ChangesTheData_AndKeepsItsOwnNameAndPairAllowed()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));
        var puebla = await CreateLocationAsync(companyA.Id, "Puebla");

        var same = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, Body("NORTE", monterrey[companyA.Id], saltillo[companyA.Id], 120.5m, 30));
        var moved = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, Body("NORTE", puebla, saltillo[companyA.Id], 120.5m, null));

        var updated = await ReadAsync<RouteResponse>(moved);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(("NORTE", puebla, "Puebla", 120.5m, null), (updated.Name, updated.OriginId, updated.OriginName, updated.DistanceKm, updated.EstimatedMinutes));
    }

    [Fact]
    public async Task Update_ToTheNameOfAnotherRoute_ReturnsANameError()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();
        var other = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Sur", originId: saltillo[companyA.Id], destinationId: monterrey[companyA.Id]));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{other.Id}", companyA.Id, Body("norte", saltillo[companyA.Id], monterrey[companyA.Id], 10m));

        Assert.Contains("name", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task Update_ToThePairOfAnotherRoute_ReturnsADestinationError()
    {
        (await CreateAsync(companyA.Id, "Norte")).EnsureSuccessStatusCode();
        var puebla = await CreateLocationAsync(companyA.Id, "Puebla");
        var other = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Sur", originId: puebla, destinationId: saltillo[companyA.Id]));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{other.Id}", companyA.Id, Body("Sur", monterrey[companyA.Id], saltillo[companyA.Id], 10m));

        Assert.Equal(RouteService.DuplicatePairMessage, Assert.Single((await ErrorsAsync(response))["destinationId"]));
    }

    [Fact]
    public async Task Update_KeepsAnInactiveLocation_ButRejectsChangingToOne()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));
        var puebla = await CreateLocationAsync(companyA.Id, "Puebla");
        await SendAsync(HttpMethod.Put, $"/api/locations/{saltillo[companyA.Id]}/status", companyA.Id, new { active = false });
        await SendAsync(HttpMethod.Put, $"/api/locations/{puebla}/status", companyA.Id, new { active = false });

        var kept = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, Body("Norte", monterrey[companyA.Id], saltillo[companyA.Id], 99m));
        var changed = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, Body("Norte", monterrey[companyA.Id], puebla, 99m));

        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(RouteService.InactiveLocationMessage, Assert.Single((await ErrorsAsync(changed))["destinationId"]));
    }

    [Fact]
    public async Task Update_WithInvalidData_ReturnsFieldErrors()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyA.Id, Body("Norte", monterrey[companyA.Id], saltillo[companyA.Id], 0m, 0));

        Assert.Equal(["distanceKm", "estimatedMinutes"], (await ErrorsAsync(response)).Keys.Order());
    }

    [Fact]
    public async Task Update_OfAnotherCompany_ReturnsNotFound()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}", companyB.Id, Body("X", monterrey[companyB.Id], saltillo[companyB.Id], 10m));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_DeactivatesAndReactivates()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var off = await ReadAsync<RouteResponse>(await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { active = false }));
        var on = await ReadAsync<RouteResponse>(await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { active = true }));

        Assert.False(off.Active);
        Assert.True(on.Active);
    }

    [Fact]
    public async Task SetStatus_WithoutTheStatus_ReturnsAnError()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}/status", companyA.Id, new { });

        Assert.Contains("active", (await ErrorsAsync(response)).Keys);
    }

    [Fact]
    public async Task SetStatus_OfAnotherCompany_ReturnsNotFound()
    {
        var route = await ReadAsync<RouteResponse>(await CreateAsync(companyA.Id, "Norte"));

        var response = await SendAsync(HttpMethod.Put, $"/api/routes/{route.Id}/status", companyB.Id, new { active = false });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static object Body(string? name, Guid originId, Guid destinationId, decimal distanceKm, int? estimatedMinutes = null) =>
        new { name, originId, destinationId, distanceKm, estimatedMinutes };

    private Task<HttpResponseMessage> CreateAsync(
        Guid companyId,
        string? name = null,
        decimal distanceKm = 85m,
        Guid? originId = null,
        Guid? destinationId = null,
        int? minutes = null) =>
        SendAsync(HttpMethod.Post, "/api/routes", companyId, Body(name, originId ?? monterrey[companyId], destinationId ?? saltillo[companyId], distanceKm, minutes));

    private async Task<Guid> CreateLocationAsync(Guid companyId, string name)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/locations", companyId, new { name });
        return (await ReadAsync<LocationResponse>(response)).Id;
    }

    private async Task<PagedResponse<RouteResponse>> ListAsync(Guid companyId, string query) =>
        await ReadAsync<PagedResponse<RouteResponse>>(await SendAsync(HttpMethod.Get, $"/api/routes{query}", companyId));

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