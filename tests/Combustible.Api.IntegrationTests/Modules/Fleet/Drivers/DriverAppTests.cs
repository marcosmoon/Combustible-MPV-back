using System.Net;

using Combustible.Api.Common.Auth;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.FuelLoads.DriverHome;

namespace Combustible.Api.IntegrationTests.Modules.Fleet.Drivers;

[Collection(IntegrationCollection.Name)]
public class DriverAppTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly ReportScenario scenario = new(factory);

    private static DateOnly Today => ReportScenario.Today;

    public async Task InitializeAsync()
    {
        factory.IdentityProvider.Reset();
        await scenario.InitializeAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Grant_CreatesTheDriverAccountOnce_AndRevokeDeletesIt()
    {
        var driver = await CreateDriverAsync(scenario.CompanyA, "Luis Ortega Paz", "Luis@empresa-a.mx");
        var url = $"/api/drivers/{driver}/app-access";

        var access = await ReportScenario.ReadAsync<DriverAppAccessResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Post, url, scenario.CompanyA.Id));
        var again = await scenario.Send(scenario.Superadmin, HttpMethod.Post, url, scenario.CompanyA.Id);

        Assert.Equal("luis@empresa-a.mx", access.Email);
        var created = Assert.Single(factory.IdentityProvider.CreatedDrivers);
        Assert.Equal(("Luis", "Ortega Paz", access.TemporaryPassword), (created.FirstName, created.LastName, created.TemporaryPassword));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.True((await GetDriverAsync(driver)).HasAppAccess);

        var revoked = await scenario.Send(scenario.Superadmin, HttpMethod.Delete, url, scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(["kc-luis@empresa-a.mx"], factory.IdentityProvider.Deleted);
        Assert.False((await GetDriverAsync(driver)).HasAppAccess);
        Assert.Equal(HttpStatusCode.Created, (await scenario.Send(scenario.Superadmin, HttpMethod.Post, url, scenario.CompanyA.Id)).StatusCode);
    }

    [Fact]
    public async Task Grant_WithoutEmail_IsRejected()
    {
        var driver = await CreateDriverAsync(scenario.CompanyA, "Sin Correo", null);

        var response = await scenario.Send(scenario.Superadmin, HttpMethod.Post, $"/api/drivers/{driver}/app-access", scenario.CompanyA.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(factory.IdentityProvider.CreatedDrivers);
    }

    [Fact]
    public async Task Home_ShowsTheDriverOwnVehicleCardAndPendingTickets()
    {
        var vehicle = await scenario.CreateVehicleAsync(scenario.CompanyA, "ABC-123");
        var driver = await CreateDriverAsync(scenario.CompanyA, "Luis Ortega", "luis@empresa-a.mx", "5204160000004821", vehicle.Id);
        var pending = await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today.AddDays(-1), driverId: driver);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, driverId: driver, ticketUuid: Guid.NewGuid().ToString());
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today, driverId: driver, authorized: false);
        await scenario.SeedLoadAsync(scenario.CompanyA, vehicle.Id, Today);
        using var app = await DriverClientAsync(driver, "luis@empresa-a.mx");

        // The company header of a driver is ignored.
        var home = await ReportScenario.ReadAsync<DriverHomeResponse>(await scenario.Send(app, HttpMethod.Get, "/api/driver/home", scenario.CompanyB.Id));

        Assert.Equal(("Luis Ortega", "Empresa A", "4821"), (home.DriverName, home.CompanyName, home.CardLastDigits));
        Assert.Equal(("ABC-123", 41m), (home.Vehicle!.Plate, home.Vehicle.TankLiters));
        var ticket = Assert.Single(home.PendingTickets);
        Assert.Equal((pending.Id, Today.AddDays(4)), (ticket.LoadId, ticket.DueDate));
    }

    [Theory]
    [InlineData("/api/drivers")]
    [InlineData("/api/fuel-loads")]
    [InlineData("/api/alerts")]
    [InlineData("/api/dashboard")]
    public async Task Driver_CannotReadTheCompanyData(string url)
    {
        var driver = await CreateDriverAsync(scenario.CompanyA, "Luis Ortega", "luis@empresa-a.mx");
        using var app = await DriverClientAsync(driver, "luis@empresa-a.mx");

        Assert.Equal(HttpStatusCode.Forbidden, (await app.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Home_IsOnlyForALinkedDriver()
    {
        using var anonymous = factory.CreateAnonymousClient();
        using var unlinked = DriverClient("kc-nadie");
        using var dispatcher = await scenario.DispatcherOfAsync(scenario.CompanyA, "ana@empresa-a.mx");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/driver/home")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unlinked.GetAsync("/api/driver/home")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.GetAsync("/api/driver/home")).StatusCode);
    }

    [Fact]
    public async Task Isolation_ADispatcherCannotGiveAccessToAnotherCompanyDriver()
    {
        var driver = await CreateDriverAsync(scenario.CompanyA, "Luis Ortega", "luis@empresa-a.mx");
        using var other = await scenario.DispatcherOfAsync(scenario.CompanyB, "beto@empresa-b.mx");

        var grant = await other.PostAsync($"/api/drivers/{driver}/app-access", null);
        var revoke = await other.DeleteAsync($"/api/drivers/{driver}/app-access");

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (grant.StatusCode, revoke.StatusCode));
        Assert.Empty(factory.IdentityProvider.CreatedDrivers);
    }

    private async Task<Guid> CreateDriverAsync(ClientResponse company, string name, string? email, string? card = null, Guid? vehicleId = null)
    {
        var corporateId = $"corp-{Guid.NewGuid():N}";
        factory.CorporateDirectory.Users[company.ExternalId] = [new(corporateId, name, email)];
        if (card is not null)
        {
            factory.CorporateDirectory.Cards[company.ExternalId] = [new(corporateId, card)];
        }

        var driver = await ReportScenario.ReadAsync<DriverResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Post, "/api/drivers", company.Id, new { corporateUserId = corporateId }));
        (await scenario.Send(scenario.Superadmin, HttpMethod.Put, $"/api/drivers/{driver.Id}/assignment", company.Id, new { vehicleId, cardNumber = card })).EnsureSuccessStatusCode();
        return driver.Id;
    }

    private async Task<DriverResponse> GetDriverAsync(Guid id) =>
        await ReportScenario.ReadAsync<DriverResponse>(await scenario.Send(scenario.Superadmin, HttpMethod.Get, $"/api/drivers/{id}", scenario.CompanyA.Id));

    private async Task<HttpClient> DriverClientAsync(Guid driverId, string email)
    {
        (await scenario.Send(scenario.Superadmin, HttpMethod.Post, $"/api/drivers/{driverId}/app-access", scenario.CompanyA.Id)).EnsureSuccessStatusCode();
        return DriverClient($"kc-{email}");
    }

    private HttpClient DriverClient(string subject)
    {
        var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, Roles.Driver);
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject);
        return client;
    }
}