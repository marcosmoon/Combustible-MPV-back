using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

namespace Combustible.Api.IntegrationTests.Modules.ClientsAndAccess;

[Collection(IntegrationCollection.Name)]
public class CompanyUsersControllerTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task InitializeAsync() => factory.ResetClientDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Create_CreatesTheUserInKeycloakAndLinksItToTheClient()
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A");

        var response = await client.PostAsJsonAsync(
            $"/api/clients/{company.Id}/users",
            new { email = " Ana.Lopez@Empresa-A.mx ", firstName = "Ana", lastName = "López" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedCompanyUserResponse>(Json))!;
        Assert.Equal("ana.lopez@empresa-a.mx", created.Email);
        Assert.Equal("Ana López", created.Name);
        Assert.Equal(TemporaryPassword.Length, created.TemporaryPassword.Length);

        var keycloakUser = Assert.Single(factory.IdentityProvider.Created);
        Assert.Equal("ana.lopez@empresa-a.mx", keycloakUser.Email);
        Assert.Equal(created.TemporaryPassword, keycloakUser.TemporaryPassword);

        var users = await client.GetFromJsonAsync<List<CompanyUserResponse>>($"/api/clients/{company.Id}/users", Json);
        var listed = Assert.Single(users!);
        Assert.Equal(created.Id, listed.Id);
        Assert.Equal("test-superadmin", listed.CreatedBy);
    }

    [Fact]
    public async Task Create_WithAnEmailAlreadyInKeycloak_ReturnsConflict()
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A");
        factory.IdentityProvider.TakenEmails.Add("ya@existe.mx");

        var response = await client.PostAsJsonAsync(
            $"/api/clients/{company.Id}/users",
            new { email = "ya@existe.mx", firstName = "Ya", lastName = "Existe" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithAnEmailLinkedToAnotherClient_ReturnsConflictWithoutCallingKeycloak()
    {
        var client = factory.CreateClient();
        var companyA = await ActivateAsync(client, "empresa-a", "Empresa A");
        var companyB = await ActivateAsync(client, "empresa-b", "Empresa B");
        (await CreateUserAsync(client, companyA.Id, "repetido@prueba.mx")).EnsureSuccessStatusCode();

        var response = await CreateUserAsync(client, companyB.Id, "repetido@prueba.mx");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(factory.IdentityProvider.Created);
    }

    [Theory]
    [InlineData("", "Ana", "López", "email")]
    [InlineData("no-es-correo", "Ana", "López", "email")]
    [InlineData("ana@prueba.mx", "", "López", "firstName")]
    [InlineData("ana@prueba.mx", "Ana", " ", "lastName")]
    public async Task Create_WithInvalidData_ReturnsBadRequest(string email, string firstName, string lastName, string field)
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A");

        var response = await client.PostAsJsonAsync($"/api/clients/{company.Id}/users", new { email, firstName, lastName });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemResponse>(Json);
        Assert.True(problem!.Errors.ContainsKey(field));
        Assert.Empty(factory.IdentityProvider.Created);
    }

    [Fact]
    public async Task Create_ForAnUnknownClient_ReturnsNotFound()
    {
        var response = await CreateUserAsync(factory.CreateClient(), Guid.NewGuid(), "ana@prueba.mx");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_WhenKeycloakIsDown_ReturnsServiceUnavailable()
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A");
        factory.IdentityProvider.Unavailable = true;

        var response = await CreateUserAsync(client, company.Id, "ana@prueba.mx");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Remove_UnlinksTheUserAndDisablesItInKeycloak()
    {
        var client = factory.CreateClient();
        var company = await ActivateAsync(client, "empresa-a", "Empresa A");
        var created = await (await CreateUserAsync(client, company.Id, "ana@prueba.mx"))
            .Content.ReadFromJsonAsync<CreatedCompanyUserResponse>(Json);

        var response = await client.DeleteAsync($"/api/clients/{company.Id}/users/{created!.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["kc-ana@prueba.mx"], factory.IdentityProvider.Disabled);
        var users = await client.GetFromJsonAsync<List<CompanyUserResponse>>($"/api/clients/{company.Id}/users", Json);
        Assert.Empty(users!);
    }

    [Fact]
    public async Task Remove_AUserOfAnotherClient_ReturnsNotFound()
    {
        var client = factory.CreateClient();
        var companyA = await ActivateAsync(client, "empresa-a", "Empresa A");
        var companyB = await ActivateAsync(client, "empresa-b", "Empresa B");
        var created = await (await CreateUserAsync(client, companyA.Id, "ana@prueba.mx"))
            .Content.ReadFromJsonAsync<CreatedCompanyUserResponse>(Json);

        var response = await client.DeleteAsync($"/api/clients/{companyB.Id}/users/{created!.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(factory.IdentityProvider.Disabled);
    }

    [Fact]
    public async Task Users_RequireASuperadmin()
    {
        var company = await ActivateAsync(factory.CreateClient(), "empresa-a", "Empresa A");

        var anonymous = await factory.CreateAnonymousClient().GetAsync($"/api/clients/{company.Id}/users");
        var dispatcher = await CreateUserAsync(factory.CreateDispatcherClient("kc-dispatcher"), company.Id, "ana@prueba.mx");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, dispatcher.StatusCode);
        Assert.Empty(factory.IdentityProvider.Created);
    }

    private static Task<HttpResponseMessage> CreateUserAsync(HttpClient client, Guid companyId, string email) =>
        client.PostAsJsonAsync($"/api/clients/{companyId}/users", new { email, firstName = "Ana", lastName = "López" });

    private async Task<ClientResponse> ActivateAsync(HttpClient client, string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        var response = await client.PostAsJsonAsync("/api/clients", new { externalId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;
    }

    private sealed record ValidationProblemResponse(Dictionary<string, string[]> Errors);
}