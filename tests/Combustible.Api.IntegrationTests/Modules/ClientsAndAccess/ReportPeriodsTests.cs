using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.ClientsAndAccess;

[Collection(IntegrationCollection.Name)]
public class ReportPeriodsTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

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
    public async Task Activation_CreatesTheDefaultPeriodsOfBothReports()
    {
        var all = await ListAsync(companyA.Id, string.Empty);

        Assert.Equal(
            [("Dashboard", 7, false), ("Dashboard", 30, true), ("Dashboard", 90, false), ("Performance", 30, false), ("Performance", 90, true), ("Performance", 180, false)],
            all.Select(p => (p.Scope.ToString(), p.Days, p.IsDefault)));
    }

    [Fact]
    public async Task List_WithoutRows_CreatesTheDefaultsOnce_AndIsIdempotent()
    {
        await DeleteAllPeriodsAsync(companyA.Id);

        var first = await ListAsync(companyA.Id, "?scope=Dashboard");
        var second = await ListAsync(companyA.Id, "?scope=Dashboard");
        var performance = await ListAsync(companyA.Id, "?scope=performance");

        Assert.Equal([7, 30, 90], first.Select(p => p.Days));
        Assert.Equal(30, Assert.Single(first, p => p.IsDefault).Days);
        Assert.Equal(first.Select(p => p.Id), second.Select(p => p.Id));
        Assert.Equal([30, 90, 180], performance.Select(p => p.Days));
        Assert.Equal(90, Assert.Single(performance, p => p.IsDefault).Days);
    }

    [Fact]
    public async Task List_WithoutScope_FillsTheMissingScopesOnly()
    {
        await DeleteAllPeriodsAsync(companyA.Id, ReportScope.Performance);

        var all = await ListAsync(companyA.Id, string.Empty);

        Assert.Equal(6, all.Count);
    }

    [Fact]
    public async Task List_FiltersByScope_AndRejectsAnInvalidOne()
    {
        var dashboard = await ListAsync(companyA.Id, "?scope=Dashboard");
        var invalid = await SendAsync(HttpMethod.Get, "/api/report-periods?scope=Weekly", companyA.Id);
        var numeric = await SendAsync(HttpMethod.Get, "/api/report-periods?scope=1", companyA.Id);

        Assert.All(dashboard, p => Assert.Equal(ReportScope.Dashboard, p.Scope));
        Assert.Contains("scope", (await ErrorsAsync(invalid)).Keys);
        Assert.Equal(HttpStatusCode.BadRequest, numeric.StatusCode);
    }

    [Fact]
    public async Task Create_ReturnsCreated_AndKeepsTheOrderByDays()
    {
        var response = await CreateAsync(companyA.Id, "Dashboard", 15, false);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<ReportPeriodResponse>(response);
        Assert.Equal((ReportScope.Dashboard, 15, false), (created.Scope, created.Days, created.IsDefault));
        Assert.Equal($"/api/report-periods/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal([7, 15, 30, 90], (await ListAsync(companyA.Id, "?scope=Dashboard")).Select(p => p.Days));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    [InlineData(-5)]
    public async Task Create_WithDaysOutOfRange_ReturnsADaysError(int days)
    {
        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "Dashboard", days, false));

        Assert.Equal(ReportPeriodService.DaysRangeMessage, Assert.Single(errors["days"]));
    }

    [Fact]
    public async Task Create_WithoutDaysOrWithAnInvalidScope_ReturnsFieldErrors()
    {
        var errors = await ErrorsAsync(await SendAsync(HttpMethod.Post, "/api/report-periods", companyA.Id, new { scope = "Otro" }));

        Assert.Equal(["days", "scope"], errors.Keys.Order());
    }

    [Fact]
    public async Task Create_DuplicateDaysInTheScope_IsRejected_ButAllowedInTheOtherScopeAndCompany()
    {
        var duplicate = await ErrorsAsync(await CreateAsync(companyA.Id, "Dashboard", 30, false));
        var otherScope = await CreateAsync(companyA.Id, "Dashboard", 180, false);
        var otherCompany = await CreateAsync(companyB.Id, "Dashboard", 30, false);

        Assert.Equal("Ya existe ese periodo.", Assert.Single(duplicate["days"]));
        Assert.Equal(HttpStatusCode.Created, otherScope.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, otherCompany.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(companyA.Id, "Performance", 7, false)).StatusCode);
    }

    [Fact]
    public async Task Create_BeyondTwelvePeriodsInAScope_IsRejected()
    {
        for (var days = 100; days < 109; days++)
        {
            (await CreateAsync(companyA.Id, "Dashboard", days, false)).EnsureSuccessStatusCode();
        }

        var errors = await ErrorsAsync(await CreateAsync(companyA.Id, "Dashboard", 200, false));

        Assert.Equal(ReportPeriodService.MaxPeriodsMessage, Assert.Single(errors["scope"]));
        Assert.Equal(12, (await ListAsync(companyA.Id, "?scope=Dashboard")).Count);
    }

    [Fact]
    public async Task Create_AsDefault_MovesTheDefaultInTheSameScopeOnly()
    {
        var created = await ReadAsync<ReportPeriodResponse>(await CreateAsync(companyA.Id, "Dashboard", 14, true));

        var dashboard = await ListAsync(companyA.Id, "?scope=Dashboard");
        var performance = await ListAsync(companyA.Id, "?scope=Performance");

        Assert.True(created.IsDefault);
        Assert.Equal(created.Id, Assert.Single(dashboard, p => p.IsDefault).Id);
        Assert.Equal(90, Assert.Single(performance, p => p.IsDefault).Days);
    }

    [Fact]
    public async Task Create_TheFirstPeriodOfAnEmptyScope_BecomesTheDefault()
    {
        await DeleteAllPeriodsAsync(companyA.Id);

        var created = await ReadAsync<ReportPeriodResponse>(await CreateAsync(companyA.Id, "Dashboard", 10, false));

        Assert.True(created.IsDefault);
    }

    [Fact]
    public async Task Update_ChangesTheDays_AndTheScopeStaysTheSame()
    {
        var period = await FindAsync(companyA.Id, "Dashboard", 7);

        var response = await SendAsync(HttpMethod.Put, $"/api/report-periods/{period.Id}", companyA.Id, new { days = 14, isDefault = false, scope = "Performance" });

        var updated = await ReadAsync<ReportPeriodResponse>(response);
        Assert.Equal((period.Id, ReportScope.Dashboard, 14, false), (updated.Id, updated.Scope, updated.Days, updated.IsDefault));
    }

    [Fact]
    public async Task Update_KeepingItsOwnDays_IsAllowed_ButAnotherPeriodsDaysAreNot()
    {
        var period = await FindAsync(companyA.Id, "Dashboard", 7);

        var same = await SendAsync(HttpMethod.Put, $"/api/report-periods/{period.Id}", companyA.Id, new { days = 7, isDefault = false });
        var duplicate = await ErrorsAsync(await SendAsync(HttpMethod.Put, $"/api/report-periods/{period.Id}", companyA.Id, new { days = 90, isDefault = false }));
        var range = await ErrorsAsync(await SendAsync(HttpMethod.Put, $"/api/report-periods/{period.Id}", companyA.Id, new { days = 400, isDefault = false }));

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal("Ya existe ese periodo.", Assert.Single(duplicate["days"]));
        Assert.Contains("days", range.Keys);
    }

    [Fact]
    public async Task Update_AsDefault_ClearsThePreviousDefault()
    {
        var period = await FindAsync(companyA.Id, "Dashboard", 7);

        (await SendAsync(HttpMethod.Put, $"/api/report-periods/{period.Id}", companyA.Id, new { days = 7, isDefault = true })).EnsureSuccessStatusCode();

        var dashboard = await ListAsync(companyA.Id, "?scope=Dashboard");
        Assert.Equal(7, Assert.Single(dashboard, p => p.IsDefault).Days);
    }

    [Fact]
    public async Task Update_UnmarkingTheOnlyDefault_IsRejected()
    {
        var current = await FindAsync(companyA.Id, "Dashboard", 30);

        var errors = await ErrorsAsync(await SendAsync(HttpMethod.Put, $"/api/report-periods/{current.Id}", companyA.Id, new { days = 30, isDefault = false }));

        Assert.Contains("isDefault", errors.Keys);
        Assert.Equal(30, Assert.Single(await ListAsync(companyA.Id, "?scope=Dashboard"), p => p.IsDefault).Days);
    }

    [Fact]
    public async Task Delete_ReturnsNoContent_AndRemovesThePeriod()
    {
        var period = await FindAsync(companyA.Id, "Dashboard", 7);

        var response = await SendAsync(HttpMethod.Delete, $"/api/report-periods/{period.Id}", companyA.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([30, 90], (await ListAsync(companyA.Id, "?scope=Dashboard")).Select(p => p.Days));
    }

    [Fact]
    public async Task Delete_TheDefault_PromotesTheLowestRemaining()
    {
        var current = await FindAsync(companyA.Id, "Dashboard", 30);

        (await SendAsync(HttpMethod.Delete, $"/api/report-periods/{current.Id}", companyA.Id)).EnsureSuccessStatusCode();

        var dashboard = await ListAsync(companyA.Id, "?scope=Dashboard");
        Assert.Equal([7, 90], dashboard.Select(p => p.Days));
        Assert.Equal(7, Assert.Single(dashboard, p => p.IsDefault).Days);
    }

    [Fact]
    public async Task Delete_TheLastPeriodOfAScope_ReturnsAnIdError()
    {
        foreach (var days in new[] { 7, 90 })
        {
            (await SendAsync(HttpMethod.Delete, $"/api/report-periods/{(await FindAsync(companyA.Id, "Dashboard", days)).Id}", companyA.Id)).EnsureSuccessStatusCode();
        }

        var last = await FindAsync(companyA.Id, "Dashboard", 30);
        var errors = await ErrorsAsync(await SendAsync(HttpMethod.Delete, $"/api/report-periods/{last.Id}", companyA.Id));

        Assert.Equal("Debe quedar al menos un periodo.", Assert.Single(errors["id"]));
        Assert.Single(await ListAsync(companyA.Id, "?scope=Dashboard"));
        Assert.Equal(3, (await ListAsync(companyA.Id, "?scope=Performance")).Count);
    }

    [Fact]
    public async Task OtherCompanysPeriod_ReturnsNotFound_OnUpdateAndDelete_AndIsNotListed()
    {
        var periodOfA = await FindAsync(companyA.Id, "Dashboard", 7);

        var update = await SendAsync(HttpMethod.Put, $"/api/report-periods/{periodOfA.Id}", companyB.Id, new { days = 8, isDefault = false });
        var delete = await SendAsync(HttpMethod.Delete, $"/api/report-periods/{periodOfA.Id}", companyB.Id);
        var listB = await ListAsync(companyB.Id, string.Empty);

        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.DoesNotContain(listB, p => p.Id == periodOfA.Id);
        Assert.Equal(7, (await FindAsync(companyA.Id, "Dashboard", 7)).Days);
    }

    [Fact]
    public async Task Dispatcher_ReadsItsOwnCompany_IgnoresTheHeader_AndCannotWrite()
    {
        (await superadmin.PostAsJsonAsync(
            $"/api/clients/{companyA.Id}/users",
            new { email = "ana@empresa-a.mx", firstName = "Ana", lastName = "López" })).EnsureSuccessStatusCode();
        await CreateAsync(companyB.Id, "Dashboard", 15, false);
        var dispatcher = factory.CreateDispatcherClient("kc-ana@empresa-a.mx");
        var periodOfA = await FindAsync(companyA.Id, "Dashboard", 7);

        var list = await SendAsync(dispatcher, HttpMethod.Get, "/api/report-periods?scope=Dashboard", companyB.Id);
        var create = await SendAsync(dispatcher, HttpMethod.Post, "/api/report-periods", companyA.Id, new { scope = "Dashboard", days = 15, isDefault = false });
        var update = await SendAsync(dispatcher, HttpMethod.Put, $"/api/report-periods/{periodOfA.Id}", companyA.Id, new { days = 8, isDefault = false });
        var delete = await SendAsync(dispatcher, HttpMethod.Delete, $"/api/report-periods/{periodOfA.Id}", companyA.Id);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal([7, 30, 90], (await ReadAsync<List<ReportPeriodResponse>>(list)).Select(p => p.Days));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    [Fact]
    public async Task Anonymous_ReturnsUnauthorized()
    {
        var anonymous = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/report-periods")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/report-periods", new { scope = "Dashboard", days = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/report-periods/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Superadmin_WithoutASelectedCompany_ReturnsForbidden()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await superadmin.GetAsync("/api/report-periods")).StatusCode);
    }

    private async Task DeleteAllPeriodsAsync(Guid companyId, ReportScope? scope = null)
    {
        await using var serviceScope = factory.Services.CreateAsyncScope();
        var db = serviceScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<ReportPeriod>().IgnoreQueryFilters()
            .Where(p => p.CompanyId == companyId && (scope == null || p.Scope == scope))
            .ExecuteDeleteAsync();
    }

    private async Task<ReportPeriodResponse> FindAsync(Guid companyId, string scope, int days) =>
        Assert.Single(await ListAsync(companyId, $"?scope={scope}"), p => p.Days == days);

    private async Task<List<ReportPeriodResponse>> ListAsync(Guid companyId, string query) =>
        await ReadAsync<List<ReportPeriodResponse>>(await SendAsync(HttpMethod.Get, $"/api/report-periods{query}", companyId));

    private Task<HttpResponseMessage> CreateAsync(Guid companyId, string scope, int days, bool isDefault) =>
        SendAsync(HttpMethod.Post, "/api/report-periods", companyId, new { scope, days, isDefault });

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Guid companyId, object? body = null) =>
        SendAsync(superadmin, method, url, companyId, body);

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