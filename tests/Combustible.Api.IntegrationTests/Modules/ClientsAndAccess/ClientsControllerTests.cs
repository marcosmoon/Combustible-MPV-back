using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.ClientsAndAccess;

[Collection(IntegrationCollection.Name)]
public class ClientsControllerTests(ApiFactory factory) : IAsyncLifetime
{
    [Fact]
    public async Task Clients_AreOnlyForSuperadmins()
    {
        var dispatcher = await factory.CreateDispatcherClient("kc-dispatcher").GetAsync("/api/clients");
        var anonymous = await factory.CreateAnonymousClient().GetAsync("/api/clients");

        Assert.Equal(HttpStatusCode.Forbidden, dispatcher.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public Task InitializeAsync() => factory.ResetClientDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Available_ReturnsCorporateCompaniesThatAreNotActivated()
    {
        factory.CorporateDirectory.Companies.AddRange(
            new CorporateCompany("empresa-a", "Empresa A"),
            new CorporateCompany("empresa-b", "Empresa B"),
            new CorporateCompany("empresa-c", "Empresa C"));
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-b" });

        var available = await client.GetFromJsonAsync<List<AvailableCompanyResponse>>("/api/clients/available", Json);

        Assert.Collection(
            available!,
            c => Assert.Equal("empresa-a", c.ExternalId),
            c => Assert.Equal("empresa-c", c.ExternalId));
    }

    [Fact]
    public async Task WhenTheCorporateDirectoryIsDown_ReturnsServiceUnavailable()
    {
        factory.CorporateDirectory.Unavailable = true;
        var client = factory.CreateClient();

        var available = await client.GetAsync("/api/clients/available");
        var activate = await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-a" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, available.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, activate.StatusCode);
    }

    [Fact]
    public async Task Activate_CreatesClientWithDefaultSettings()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));

        var response = await factory.CreateClient().PostAsJsonAsync("/api/clients", new { externalId = "empresa-a" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;
        Assert.Null(response.Headers.Location);
        Assert.Equal("empresa-a", created.ExternalId);
        Assert.Equal("Empresa A", created.Name);
        Assert.NotEqual(default, created.ActivatedAt);

        var saved = await QueryAsync(async db =>
        {
            var savedClient = await db.Set<Client>().AsNoTracking().SingleAsync(c => c.Id == created.Id);
            var settings = await db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id);
            return (Client: savedClient, Settings: settings);
        });
        Assert.Equal("test-superadmin", saved.Client.ActivatedBy);
        Assert.Equal("MX", saved.Client.CountryCode);
        Assert.Equal(ClientSettingsDefaults.PerformanceTolerancePercent, saved.Settings.PerformanceTolerancePercent);
        Assert.Equal(ClientSettingsDefaults.PriceTolerancePercent, saved.Settings.PriceTolerancePercent);
        Assert.Equal(ClientSettingsDefaults.DefaultKmPerDay, saved.Settings.DefaultKmPerDay);
        Assert.Equal(20m, saved.Settings.PerformanceTolerancePercent);
        Assert.Equal(5m, saved.Settings.PriceTolerancePercent);
        Assert.Equal(120m, saved.Settings.DefaultKmPerDay);
        Assert.Equal(2m, saved.Settings.SplittingWindowHours);
        Assert.Equal(22, saved.Settings.RestrictedHoursStart);
        Assert.Equal(6, saved.Settings.RestrictedHoursEnd);
        Assert.Equal(15m, saved.Settings.CapMarginPercent);
        Assert.Equal(120m, saved.Settings.DefaultDistanceKm);
        Assert.Equal((5, 1m), (saved.Settings.TicketDeadlineDays, saved.Settings.TicketAmountTolerancePercent));
        Assert.Equal(ControlMode.Blocking, saved.Settings.IdentityMode);
        Assert.Equal(ControlMode.Blocking, saved.Settings.AmountCapMode);
        Assert.Equal(ControlMode.Informative, saved.Settings.GpsMode);
        Assert.Equal(ControlMode.Informative, saved.Settings.OdometerPhotoMode);
    }

    [Theory]
    [InlineData("ES", ClientService.UnsupportedCountryMessage)]
    [InlineData("CO", ClientService.UnsupportedCountryMessage)]
    [InlineData(null, ClientService.NoCountryMessage)]
    public async Task Activate_OfACountryWithoutRules_ReturnsFieldError(string? countryCode, string message)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-x", "Empresa X", CountryCode: countryCode));

        var response = await factory.CreateClient().PostAsJsonAsync("/api/clients", new { externalId = "empresa-x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Equal(message, Assert.Single(problem!.Errors["externalId"]));
        Assert.False(await QueryAsync(db => db.Set<Client>().AnyAsync()));
    }

    [Fact]
    public async Task Activate_WithUnknownCompany_ReturnsFieldError()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/clients", new { externalId = "no-existe" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Equal(ClientService.NotInDirectoryMessage, Assert.Single(problem!.Errors["externalId"]));
    }

    [Fact]
    public async Task Activate_WithoutCompany_ReturnsFieldError()
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/clients", new { externalId = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("externalId", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Activate_TrimsAndIgnoresCaseOfTheCompanyId()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/clients", new { externalId = "  EMPRESA-A  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;
        Assert.Equal("empresa-a", created.ExternalId);
    }

    [Fact]
    public async Task Activate_Twice_ReturnsConflict()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-a" });
        var response = await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-a" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>(Json);
        Assert.Equal(ClientService.DuplicateMessage, problem!.Detail);
        Assert.Equal(1, await QueryAsync(db => db.Set<Client>().CountAsync(c => c.ExternalId == "empresa-a")));
    }

    [Fact]
    public async Task List_ReturnsActivatedClientsSortedByName()
    {
        factory.CorporateDirectory.Companies.AddRange(
            new CorporateCompany("empresa-b", "Zeta"),
            new CorporateCompany("empresa-a", "Alfa"));
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-b" });
        await client.PostAsJsonAsync("/api/clients", new { externalId = "empresa-a" });

        var list = await client.GetFromJsonAsync<List<ClientResponse>>("/api/clients", Json);

        Assert.Collection(
            list!,
            c => Assert.Equal("Alfa", c.Name),
            c => Assert.Equal("Zeta", c.Name));
        Assert.All(list!, c => Assert.NotEqual(default, c.ActivatedAt));
    }

    [Fact]
    public async Task GetSettings_ReturnsTheClientAndItsParameters()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var settings = await client.GetFromJsonAsync<ClientSettingsResponse>($"/api/clients/{created.Id}/settings", Json);

        Assert.Equal(created.Id, settings!.ClientId);
        Assert.Equal("Empresa A", settings.ClientName);
        Assert.Equal(20m, settings.PerformanceTolerancePercent);
        Assert.Equal(5m, settings.PriceTolerancePercent);
        Assert.Equal(120m, settings.DefaultKmPerDay);
        Assert.Equal(2m, settings.SplittingWindowHours);
        Assert.Equal(22, settings.RestrictedHoursStart);
        Assert.Equal(6, settings.RestrictedHoursEnd);
        Assert.Null(settings.UpdatedAt);
        Assert.Null(settings.UpdatedBy);
    }

    [Fact]
    public async Task GetSettings_ForAnUnknownClient_ReturnsNotFound()
    {
        var response = await factory.CreateClient().GetAsync($"/api/clients/{Guid.NewGuid()}/settings");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateSettings_SavesTheNewValuesAndTheAudit()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 12.5m, priceTolerancePercent = 8m, defaultKmPerDay = 90m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(12.5m, updated.PerformanceTolerancePercent);
        Assert.Equal(8m, updated.PriceTolerancePercent);
        Assert.Equal(90m, updated.DefaultKmPerDay);
        Assert.Equal("test-superadmin", updated.UpdatedBy);
        Assert.NotNull(updated.UpdatedAt);

        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(12.5m, saved.PerformanceTolerancePercent);
        Assert.Equal(8m, saved.PriceTolerancePercent);
        Assert.Equal(90m, saved.DefaultKmPerDay);
        Assert.Equal("test-superadmin", saved.UpdatedBy);
        Assert.NotNull(saved.UpdatedAt);
    }

    [Fact]
    public async Task UpdateSettings_AcceptsTheBoundaries()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 0m, priceTolerancePercent = 100m, defaultKmPerDay = 0.01m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(0m, updated.PerformanceTolerancePercent);
        Assert.Equal(100m, updated.PriceTolerancePercent);
        Assert.Equal(0.01m, updated.DefaultKmPerDay);
    }

    [Fact]
    public async Task UpdateSettings_WithValuesOutOfRange_ReturnsFieldErrorsAndKeepsThePreviousValues()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = -1m, priceTolerancePercent = 101m, defaultKmPerDay = 0m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Equal(
            "La tolerancia de rendimiento debe estar entre 0 y 100.",
            Assert.Single(problem!.Errors["performanceTolerancePercent"]));
        Assert.Equal(
            "La tolerancia de precio debe estar entre 0 y 100.",
            Assert.Single(problem.Errors["priceTolerancePercent"]));
        Assert.Contains("mayores que cero", Assert.Single(problem.Errors["defaultKmPerDay"]));

        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(20m, saved.PerformanceTolerancePercent);
        Assert.Equal(5m, saved.PriceTolerancePercent);
        Assert.Equal(120m, saved.DefaultKmPerDay);
        Assert.Null(saved.UpdatedAt);
    }

    [Fact]
    public async Task UpdateSettings_WithoutValues_ReturnsAFieldErrorForEachParameter()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Equal("Captura la tolerancia de rendimiento.", Assert.Single(problem!.Errors["performanceTolerancePercent"]));
        Assert.Equal("Captura la tolerancia de precio.", Assert.Single(problem.Errors["priceTolerancePercent"]));
        Assert.Equal("Captura los km por día por defecto.", Assert.Single(problem.Errors["defaultKmPerDay"]));
        Assert.Equal("Captura la ventana de fraccionamiento.", Assert.Single(problem.Errors["splittingWindowHours"]));
        Assert.Equal("Captura el inicio del horario restringido.", Assert.Single(problem.Errors["restrictedHoursStart"]));
        Assert.Equal("Captura el fin del horario restringido.", Assert.Single(problem.Errors["restrictedHoursEnd"]));
        Assert.Equal("Captura el margen del monto tope.", Assert.Single(problem.Errors["capMarginPercent"]));
        Assert.Equal("Captura la distancia por defecto.", Assert.Single(problem.Errors["defaultDistanceKm"]));
        Assert.Equal("Captura el plazo de comprobación.", Assert.Single(problem.Errors["ticketDeadlineDays"]));
        Assert.Equal("Captura la tolerancia del monto del ticket.", Assert.Single(problem.Errors["ticketAmountTolerancePercent"]));
        Assert.Equal("Captura el modo del control de identidad (Blocking o Informative).", Assert.Single(problem.Errors["identityMode"]));
        Assert.Equal("Captura el modo del control de monto tope (Blocking o Informative).", Assert.Single(problem.Errors["amountCapMode"]));
        Assert.Equal("Captura el modo del control de presencia en la gasolinera (Blocking o Informative).", Assert.Single(problem.Errors["gpsMode"]));
        Assert.Equal("Captura el modo del control de foto del odómetro (Blocking o Informative).", Assert.Single(problem.Errors["odometerPhotoMode"]));
    }

    [Fact]
    public async Task UpdateSettings_ForAnUnknownClient_ReturnsNotFound()
    {
        var response = await factory.CreateClient().PutAsJsonAsync(
            $"/api/clients/{Guid.NewGuid()}/settings",
            new { performanceTolerancePercent = 10m, priceTolerancePercent = 10m, defaultKmPerDay = 100m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateSettings_RoundsTheValuesToTheStoredPrecision()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 12.345m, priceTolerancePercent = 99.994m, defaultKmPerDay = 90.005m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(12.35m, updated.PerformanceTolerancePercent);
        Assert.Equal(99.99m, updated.PriceTolerancePercent);
        Assert.Equal(90.01m, updated.DefaultKmPerDay);

        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(12.35m, saved.PerformanceTolerancePercent);
        Assert.Equal(99.99m, saved.PriceTolerancePercent);
        Assert.Equal(90.01m, saved.DefaultKmPerDay);
    }

    [Fact]
    public async Task UpdateSettings_WithKilometersThatRoundToZero_ReturnsAFieldError()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 10m, priceTolerancePercent = 10m, defaultKmPerDay = 0.004m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("mayores que cero", Assert.Single(problem!.Errors["defaultKmPerDay"]));

        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(120m, saved.DefaultKmPerDay);
    }

    [Fact]
    public async Task UpdateSettings_WithKilometersAboveTheStoredMaximum_ReturnsAFieldError()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 10m, priceTolerancePercent = 10m, defaultKmPerDay = 1_000_000m, splittingWindowHours = 2m, restrictedHoursStart = 22, restrictedHoursEnd = 6, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(Json);
        Assert.Contains("999,999.99", Assert.Single(problem!.Errors["defaultKmPerDay"]));
    }

    [Fact]
    public async Task UpdateSettings_SavesTheSplittingWindowAndTheRestrictedHours()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 20m, priceTolerancePercent = 5m, defaultKmPerDay = 120m, splittingWindowHours = 3.5m, restrictedHoursStart = 0, restrictedHoursEnd = 23, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(3.5m, updated.SplittingWindowHours);
        Assert.Equal(0, updated.RestrictedHoursStart);
        Assert.Equal(23, updated.RestrictedHoursEnd);
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(3.5m, saved.SplittingWindowHours);
        Assert.Equal(0, saved.RestrictedHoursStart);
        Assert.Equal(23, saved.RestrictedHoursEnd);
    }

    [Fact]
    public async Task UpdateSettings_SavesTheAmountCapParametersAndTheModes()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", CapBody(margin: 22.505m, distance: 9_999.99m, "Informative", "Informative", "Blocking", "Blocking"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal((22.51m, 9_999.99m), (updated.CapMarginPercent, updated.DefaultDistanceKm));
        Assert.Equal(
            (ControlMode.Informative, ControlMode.Informative, ControlMode.Blocking, ControlMode.Blocking),
            (updated.IdentityMode, updated.AmountCapMode, updated.GpsMode, updated.OdometerPhotoMode));
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal((22.51m, 9_999.99m), (saved.CapMarginPercent, saved.DefaultDistanceKm));
        Assert.Equal(
            (ControlMode.Informative, ControlMode.Informative, ControlMode.Blocking, ControlMode.Blocking),
            (saved.IdentityMode, saved.AmountCapMode, saved.GpsMode, saved.OdometerPhotoMode));
    }

    [Theory]
    [InlineData(0, 0.01)]
    [InlineData(100, 9999.99)]
    public async Task UpdateSettings_AcceptsTheBoundariesOfTheCapMarginAndTheDefaultDistance(double margin, double distance)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", CapBody((decimal)margin, (decimal)distance, "Blocking", "Blocking", "Informative", "Informative"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(-0.01, 120, "capMarginPercent")]
    [InlineData(100.01, 120, "capMarginPercent")]
    [InlineData(15, 0, "defaultDistanceKm")]
    [InlineData(15, 0.004, "defaultDistanceKm")]
    [InlineData(15, 10000, "defaultDistanceKm")]
    public async Task UpdateSettings_WithAMarginOrDistanceOutOfRange_ReturnsAFieldErrorAndKeepsTheValues(double margin, double distance, string field)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", CapBody((decimal)margin, (decimal)distance, "Blocking", "Blocking", "Informative", "Informative"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemResponse>(Json))!;
        Assert.Contains(field, problem.Errors.Keys);
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal((15m, 120m), (saved.CapMarginPercent, saved.DefaultDistanceKm));
    }

    [Fact]
    public async Task UpdateSettings_SavesTheTicketParameters()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", TicketBody(30, 2.505m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal((30, 2.51m), (updated.TicketDeadlineDays, updated.TicketAmountTolerancePercent));
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal((30, 2.51m), (saved.TicketDeadlineDays, saved.TicketAmountTolerancePercent));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(90, 100)]
    public async Task UpdateSettings_AcceptsTheBoundariesOfTheTicketParameters(int days, double tolerance)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", TicketBody(days, (decimal)tolerance));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(0, 1, "ticketDeadlineDays", "El plazo de comprobación debe estar entre 1 y 90 días.")]
    [InlineData(91, 1, "ticketDeadlineDays", "El plazo de comprobación debe estar entre 1 y 90 días.")]
    [InlineData(5, -0.01, "ticketAmountTolerancePercent", "La tolerancia del monto del ticket debe estar entre 0 y 100.")]
    [InlineData(5, 100.01, "ticketAmountTolerancePercent", "La tolerancia del monto del ticket debe estar entre 0 y 100.")]
    public async Task UpdateSettings_WithTicketParametersOutOfRange_ReturnsAFieldErrorAndKeepsTheValues(int days, double tolerance, string field, string message)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", TicketBody(days, (decimal)tolerance));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemResponse>(Json))!;
        Assert.Equal(message, Assert.Single(problem.Errors[field]));
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal((5, 1m), (saved.TicketDeadlineDays, saved.TicketAmountTolerancePercent));
    }

    private static object TicketBody(int days, decimal tolerance) => new
    {
        performanceTolerancePercent = 20m,
        priceTolerancePercent = 5m,
        defaultKmPerDay = 120m,
        splittingWindowHours = 2m,
        restrictedHoursStart = 22,
        restrictedHoursEnd = 6,
        capMarginPercent = 15m,
        defaultDistanceKm = 120m,
        ticketDeadlineDays = days,
        ticketAmountTolerancePercent = tolerance,
        identityMode = "Blocking",
        amountCapMode = "Blocking",
        gpsMode = "Informative",
        odometerPhotoMode = "Informative",
    };

    [Fact]
    public async Task UpdateSettings_WithAnUnknownMode_ReturnsBadRequestAndKeepsTheModes()
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync($"/api/clients/{created.Id}/settings", CapBody(15m, 120m, "Maybe", "Blocking", "Informative", "Informative"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(ControlMode.Blocking, saved.IdentityMode);
    }

    private static object CapBody(decimal margin, decimal distance, string identity, string amountCap, string gps, string odometerPhoto) => new
    {
        performanceTolerancePercent = 20m,
        priceTolerancePercent = 5m,
        defaultKmPerDay = 120m,
        splittingWindowHours = 2m,
        restrictedHoursStart = 22,
        restrictedHoursEnd = 6,
        capMarginPercent = margin,
        defaultDistanceKm = distance,
        ticketDeadlineDays = 5,
        ticketAmountTolerancePercent = 1m,
        identityMode = identity,
        amountCapMode = amountCap,
        gpsMode = gps,
        odometerPhotoMode = odometerPhoto,
    };

    [Theory]
    [InlineData(0.1, 0, 0)]
    [InlineData(168, 23, 23)]
    [InlineData(2.04, 5, 5)]
    public async Task UpdateSettings_AcceptsTheBoundariesOfTheSplittingWindowAndHours(double window, int start, int end)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 20m, priceTolerancePercent = 5m, defaultKmPerDay = 120m, splittingWindowHours = (decimal)window, restrictedHoursStart = start, restrictedHoursEnd = end, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ClientSettingsResponse>(Json))!;
        Assert.Equal(Math.Round((decimal)window, 1), updated.SplittingWindowHours);
    }

    [Theory]
    [InlineData(0, 22, 6)]
    [InlineData(0.04, 22, 6)]
    [InlineData(-1, 22, 6)]
    [InlineData(168.1, 22, 6)]
    [InlineData(2, -1, 6)]
    [InlineData(2, 22, 24)]
    [InlineData(2, 24, -1)]
    public async Task UpdateSettings_WithAWindowOrHoursOutOfRange_ReturnsFieldErrorsAndKeepsTheValues(double window, int start, int end)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany("empresa-a", "Empresa A"));
        var client = factory.CreateClient();
        var created = await ActivateAsync(client, "empresa-a");

        var response = await client.PutAsJsonAsync(
            $"/api/clients/{created.Id}/settings",
            new { performanceTolerancePercent = 20m, priceTolerancePercent = 5m, defaultKmPerDay = 120m, splittingWindowHours = (decimal)window, restrictedHoursStart = start, restrictedHoursEnd = end, capMarginPercent = 15m, defaultDistanceKm = 120m, ticketDeadlineDays = 5, ticketAmountTolerancePercent = 1m, identityMode = "Blocking", amountCapMode = "Blocking", gpsMode = "Informative", odometerPhotoMode = "Informative" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemResponse>(Json))!;
        if (window is <= 0 or > 168 or < 0.05)
        {
            Assert.Equal("La ventana de fraccionamiento debe ser mayor que 0 y no más de 168 horas.", Assert.Single(problem.Errors["splittingWindowHours"]));
        }

        if (start is < 0 or > 23)
        {
            Assert.Equal("El inicio del horario restringido debe ser una hora entre 0 y 23.", Assert.Single(problem.Errors["restrictedHoursStart"]));
        }

        if (end is < 0 or > 23)
        {
            Assert.Equal("El fin del horario restringido debe ser una hora entre 0 y 23.", Assert.Single(problem.Errors["restrictedHoursEnd"]));
        }

        var saved = await QueryAsync(db => db.Set<ClientSettings>().AsNoTracking().SingleAsync(s => s.CompanyId == created.Id));
        Assert.Equal(2m, saved.SplittingWindowHours);
        Assert.Equal(22, saved.RestrictedHoursStart);
        Assert.Equal(6, saved.RestrictedHoursEnd);
        Assert.Null(saved.UpdatedAt);
    }

    private static async Task<ClientResponse> ActivateAsync(HttpClient client, string externalId)
    {
        var response = await client.PostAsJsonAsync("/api/clients", new { externalId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;
    }

    private async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private sealed record ProblemResponse(Dictionary<string, string[]> Errors);

    private sealed record ProblemDetailsResponse(string? Detail);
}