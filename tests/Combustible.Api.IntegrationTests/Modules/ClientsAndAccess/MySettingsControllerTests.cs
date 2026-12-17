using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

namespace Combustible.Api.IntegrationTests.Modules.ClientsAndAccess;

[Collection(IntegrationCollection.Name)]
public class MySettingsControllerTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public Task InitializeAsync() => factory.ResetClientDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Get_ReturnsTheSettingsOfTheSelectedCompanyOnly()
    {
        var client = factory.CreateClient();
        var companyA = await ActivateAsync(client, "empresa-a", "Empresa A", performance: 8m, price: 4m, km: 150m);
        var companyB = await ActivateAsync(client, "empresa-b", "Empresa B", performance: 30m, price: 9m, km: 90m);

        var responseA = await GetAsync(client, companyA.Id);
        var responseB = await GetAsync(client, companyB.Id);

        Assert.Equal(HttpStatusCode.OK, responseA.StatusCode);
        var settingsA = (await responseA.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(companyA.Id, settingsA.ClientId);
        Assert.Equal("Empresa A", settingsA.ClientName);
        Assert.Equal(8m, settingsA.PerformanceTolerancePercent);
        Assert.Equal(4m, settingsA.PriceTolerancePercent);
        Assert.Equal(150m, settingsA.DefaultKmPerDay);

        Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);
        var settingsB = (await responseB.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(companyB.Id, settingsB.ClientId);
        Assert.Equal("Empresa B", settingsB.ClientName);
        Assert.Equal(30m, settingsB.PerformanceTolerancePercent);
        Assert.Equal(9m, settingsB.PriceTolerancePercent);
        Assert.Equal(90m, settingsB.DefaultKmPerDay);
    }

    [Fact]
    public async Task Get_WithoutTheCompanyHeader_ReturnsForbidden()
    {
        var response = await factory.CreateClient().GetAsync("/api/my/settings");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
        Assert.Equal("Selecciona una empresa para consultar sus parámetros.", problem!.Detail);
    }

    [Fact]
    public async Task Get_WithAMalformedCompanyHeader_ReturnsBadRequest()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/my/settings");
        request.Headers.Add("X-Company-Id", "no-es-un-guid");
        var response = await factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
        Assert.Contains("X-Company-Id", problem!.Detail);
    }

    [Fact]
    public async Task Get_WithAnUnknownCompany_ReturnsNotFound()
    {
        var response = await GetAsync(factory.CreateClient(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
        Assert.Equal("La empresa seleccionada no está activada.", problem!.Detail);
    }

    [Fact]
    public async Task Get_ReflectsTheUpdatedParameters()
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A", performance: 20m, price: 5m, km: 120m);

        var update = await client.PutAsJsonAsync(
            $"/api/clients/{company.Id}/settings",
            new { performanceTolerancePercent = 12m, priceTolerancePercent = 7m, defaultKmPerDay = 100m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });
        update.EnsureSuccessStatusCode();

        var response = await GetAsync(client, company.Id);
        var settings = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;

        Assert.Equal(12m, settings.PerformanceTolerancePercent);
        Assert.Equal(7m, settings.PriceTolerancePercent);
        Assert.Equal(100m, settings.DefaultKmPerDay);
    }

    [Fact]
    public async Task Get_ReturnsTheSplittingWindowAndTheRestrictedHoursOfTheCompany()
    {
        var client = factory.CreateClient();
        var companyA = await ActivateAsync(client, "empresa-a", "Empresa A", performance: 20m, price: 5m, km: 120m);
        var companyB = await ActivateAsync(client, "empresa-b", "Empresa B", performance: 20m, price: 5m, km: 120m);
        (await client.PutAsJsonAsync(
            $"/api/clients/{companyA.Id}/settings",
            new { performanceTolerancePercent = 20m, priceTolerancePercent = 5m, defaultKmPerDay = 120m, splittingWindowHours = 4.5m, restrictedHoursStart = 20, restrictedHoursEnd = 5, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" }))
            .EnsureSuccessStatusCode();

        var settingsA = (await (await GetAsync(client, companyA.Id)).Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        var settingsB = (await (await GetAsync(client, companyB.Id)).Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;

        Assert.Equal((4.5m, 20, 5), (settingsA.SplittingWindowHours, settingsA.RestrictedHoursStart, settingsA.RestrictedHoursEnd));
        Assert.Equal((2m, 22, 6), (settingsB.SplittingWindowHours, settingsB.RestrictedHoursStart, settingsB.RestrictedHoursEnd));
    }

    [Fact]
    public async Task Get_AsADispatcher_ReturnsTheLinkedCompanyAndIgnoresTheHeader()
    {
        var superadmin = factory.CreateClient();
        var companyA = await ActivateAsync(superadmin, "empresa-a", "Empresa A", performance: 8m, price: 4m, km: 150m);
        var companyB = await ActivateAsync(superadmin, "empresa-b", "Empresa B", performance: 30m, price: 9m, km: 90m);
        var created = await superadmin.PostAsJsonAsync(
            $"/api/clients/{companyA.Id}/users",
            new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" });
        created.EnsureSuccessStatusCode();

        var response = await GetAsync(factory.CreateDispatcherClient("kc-ana@empresa-a.mx"), companyB.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(companyA.Id, settings.ClientId);
        Assert.Equal((2m, 22, 6), (settings.SplittingWindowHours, settings.RestrictedHoursStart, settings.RestrictedHoursEnd));
    }

    [Fact]
    public async Task Get_AsADispatcher_ReturnsTheAmountCapParametersAndTheModesOfItsCompany()
    {
        var superadmin = factory.CreateClient();
        var companyA = await ActivateAsync(superadmin, "empresa-a", "Empresa A", performance: 8m, price: 4m, km: 150m);
        var companyB = await ActivateAsync(superadmin, "empresa-b", "Empresa B", performance: 30m, price: 9m, km: 90m);
        (await superadmin.PutAsJsonAsync(
            $"/api/clients/{companyA.Id}/settings",
            new
            {
                performanceTolerancePercent = 8m,
                priceTolerancePercent = 4m,
                defaultKmPerDay = 150m,
                splittingWindowHours = 2m,
                restrictedHoursStart = 22,
                restrictedHoursEnd = 6,
                capMarginPercent = 30m,
                defaultDistanceKm = 200m,
                ticketDeadlineDays = 12,
                ticketAmountTolerancePercent = 2.5m,
                identityMode = "Informative",
                amountCapMode = "Informative",
                gpsMode = "Blocking",
                odometerPhotoMode = "Blocking",
            })).EnsureSuccessStatusCode();
        (await superadmin.PostAsJsonAsync(
            $"/api/clients/{companyA.Id}/users",
            new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" })).EnsureSuccessStatusCode();

        var response = await GetAsync(factory.CreateDispatcherClient("kc-ana@empresa-a.mx"), companyB.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(companyA.Id, settings.ClientId);
        Assert.Equal((30m, 200m), (settings.CapMarginPercent, settings.DefaultDistanceKm));
        Assert.Equal((12, 2.5m), (settings.TicketDeadlineDays, settings.TicketAmountTolerancePercent));
        Assert.Equal(
            (ControlMode.Informative, ControlMode.Informative, ControlMode.Blocking, ControlMode.Blocking),
            (settings.IdentityMode, settings.AmountCapMode, settings.GpsMode, settings.OdometerPhotoMode));
        var other = (await (await GetAsync(superadmin, companyB.Id)).Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal((15m, 120m, ControlMode.Blocking), (other.CapMarginPercent, other.DefaultDistanceKm, other.IdentityMode));
        Assert.Equal((5, 1m), (other.TicketDeadlineDays, other.TicketAmountTolerancePercent));
    }

    [Fact]
    public async Task Get_AsADispatcherNotLinkedToAClient_ReturnsForbidden()
    {
        var company = await ActivateAsync(factory.CreateClient(), "empresa-a", "Empresa A", performance: 8m, price: 4m, km: 150m);

        var response = await GetAsync(factory.CreateDispatcherClient("kc-sin-empresa"), company.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
        Assert.Equal("Tu usuario no está ligado a una empresa activada.", problem!.Detail);
    }

    [Fact]
    public async Task Get_WithoutSigningIn_ReturnsUnauthorized()
    {
        var response = await factory.CreateAnonymousClient().GetAsync("/api/my/settings");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, Guid companyId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/my/settings");
        request.Headers.Add("X-Company-Id", companyId.ToString());
        return await client.SendAsync(request);
    }

    private async Task<ClientResponse> ActivateAsync(
        HttpClient client,
        string externalId,
        string name,
        decimal performance,
        decimal price,
        decimal km)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        var response = await client.PostAsJsonAsync("/api/clients", new { externalId });
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;

        var update = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new
            {
                performanceTolerancePercent = performance,
                priceTolerancePercent = price,
                defaultKmPerDay = km,
                splittingWindowHours = 2m,
                restrictedHoursStart = 22,
                restrictedHoursEnd = 6,
                capMarginPercent = 15m,
                defaultDistanceKm = 120m,
                ticketDeadlineDays = 5,
                ticketAmountTolerancePercent = 1m,
                identityMode = "Blocking",
                amountCapMode = "Blocking",
                gpsMode = "Informative",
                odometerPhotoMode = "Informative",
            });
        update.EnsureSuccessStatusCode();

        return created;
    }

    private sealed record ProblemDetailsResponse(string? Detail);
}