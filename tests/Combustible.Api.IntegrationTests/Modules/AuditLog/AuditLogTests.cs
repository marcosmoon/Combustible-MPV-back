using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.AuditLog;

[Collection(IntegrationCollection.Name)]
public class AuditLogTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly object DefaultRules = new
    {
        performanceTolerancePercent = 20m,
        priceTolerancePercent = 5m,
        defaultKmPerDay = 120m,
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
    };

    public Task InitializeAsync() => factory.ResetClientDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UpdatingTheRules_RecordsWhoChangedWhatAndTheOldValues()
    {
        var company = await ActivateAsync("empresa-a", "Empresa A");

        var response = await factory.CreateClient().PutAsJsonAsync(
            $"/api/clients/{company.Id}/settings",
            new
            {
                performanceTolerancePercent = 12.5m,
                priceTolerancePercent = 5m,
                defaultKmPerDay = 120m,
                splittingWindowHours = 2m,
                restrictedHoursStart = 22,
                restrictedHoursEnd = 6,
                capMarginPercent = 15m,
                defaultDistanceKm = 120m,
                ticketDeadlineDays = 5,
                ticketAmountTolerancePercent = 1m,
                identityMode = "Informative",
                amountCapMode = "Blocking",
                gpsMode = "Informative",
                odometerPhotoMode = "Informative",
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(await EntriesAsync());
        Assert.Equal(company.Id, entry.CompanyId);
        Assert.Equal("test-superadmin", entry.UserName);
        Assert.Equal(AuditAction.Updated, entry.Action);
        Assert.Equal("ClientSettings", entry.EntityType);
        Assert.Equal(company.Id, entry.EntityId);
        Assert.Equal("Cambió las reglas de la empresa", entry.Summary);
        Assert.True(DateTimeOffset.UtcNow - entry.OccurredAt < TimeSpan.FromMinutes(5));

        using var before = JsonDocument.Parse(entry.Before!);
        using var after = JsonDocument.Parse(entry.After!);
        Assert.Equal(["identityMode", "performanceTolerancePercent"], before.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(20m, before.RootElement.GetProperty("performanceTolerancePercent").GetDecimal());
        Assert.Equal(12.5m, after.RootElement.GetProperty("performanceTolerancePercent").GetDecimal());
        Assert.Equal("Blocking", before.RootElement.GetProperty("identityMode").GetString());
        Assert.Equal("Informative", after.RootElement.GetProperty("identityMode").GetString());
        Assert.Equal(["identityMode", "performanceTolerancePercent"], after.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UpdatingTheRulesWithTheSameValues_DoesNotRecordAnything()
    {
        var company = await ActivateAsync("empresa-a", "Empresa A");

        var response = await factory.CreateClient().PutAsJsonAsync($"/api/clients/{company.Id}/settings", DefaultRules);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task UpdatingTheRulesWithInvalidValues_DoesNotRecordAnything()
    {
        var company = await ActivateAsync("empresa-a", "Empresa A");

        var response = await factory.CreateClient().PutAsJsonAsync($"/api/clients/{company.Id}/settings", new { performanceTolerancePercent = 500m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await EntriesAsync());
    }

    [Fact]
    public async Task List_ReturnsTheNewestFirstWithTheCompanyName()
    {
        var company = await ActivateAsync("empresa-a", "Empresa A");
        var older = await SeedAsync(company.Id, At(2026, 3, 1, 12), "ana");
        var newer = await SeedAsync(company.Id, At(2026, 3, 2, 12), "luis");
        var noCompany = await SeedAsync(null, At(2026, 3, 3, 12), "ana", entityType: "Other");

        var page = await ListAsync("");

        Assert.Equal(3, page.Total);
        Assert.Equal([noCompany, newer, older], page.Items.Select(i => i.Id));
        var item = page.Items[1];
        Assert.Equal(company.Id, item.CompanyId);
        Assert.Equal("Empresa A", item.CompanyName);
        Assert.Equal("luis", item.UserName);
        Assert.Equal(AuditAction.Updated, item.Action);
        Assert.Equal("ClientSettings", item.EntityType);
        Assert.Equal("Cambió las reglas de la empresa", item.Summary);
        Assert.Equal("""{"a":1}""", item.Before);
        Assert.Equal("""{"a":2}""", item.After);
        Assert.Null(page.Items[0].CompanyName);
        Assert.Null(page.Items[0].CompanyId);
    }

    [Fact]
    public async Task List_FiltersByCompanyEntityTypeAndUser()
    {
        var companyA = await ActivateAsync("empresa-a", "Empresa A");
        var companyB = await ActivateAsync("empresa-b", "Empresa B");
        var a1 = await SeedAsync(companyA.Id, At(2026, 3, 1, 12), "ana");
        var a2 = await SeedAsync(companyA.Id, At(2026, 3, 2, 12), "luis", entityType: "Vehicle");
        var b1 = await SeedAsync(companyB.Id, At(2026, 3, 3, 12), "ana");

        Assert.Equal([b1], (await ListAsync($"companyId={companyB.Id}")).Items.Select(i => i.Id));
        Assert.Equal([a2, a1], (await ListAsync($"companyId={companyA.Id}")).Items.Select(i => i.Id));
        Assert.Equal([a2], (await ListAsync("entityType=Vehicle")).Items.Select(i => i.Id));
        Assert.Equal([b1, a1], (await ListAsync("userName=ana")).Items.Select(i => i.Id));
        Assert.Equal([a1], (await ListAsync($"companyId={companyA.Id}&entityType=ClientSettings&userName=ana")).Items.Select(i => i.Id));
        Assert.Empty((await ListAsync($"companyId={Guid.NewGuid()}")).Items);
    }

    [Fact]
    public async Task List_FiltersByDatesInMexicoCityTime()
    {
        // Mexico City is UTC-6 all year: local midnight of 10 March is 06:00 UTC.
        var beforeMidnight = await SeedAsync(null, new DateTimeOffset(2026, 3, 10, 5, 59, 0, TimeSpan.Zero), "ana");
        var atMidnight = await SeedAsync(null, new DateTimeOffset(2026, 3, 10, 6, 0, 0, TimeSpan.Zero), "ana");
        var lateEvening = await SeedAsync(null, new DateTimeOffset(2026, 3, 11, 5, 59, 0, TimeSpan.Zero), "ana");
        var nextDay = await SeedAsync(null, new DateTimeOffset(2026, 3, 11, 6, 0, 0, TimeSpan.Zero), "ana");

        Assert.Equal([lateEvening, atMidnight], (await ListAsync("from=2026-03-10&to=2026-03-10")).Items.Select(i => i.Id));
        Assert.Equal([nextDay, lateEvening, atMidnight], (await ListAsync("from=2026-03-10")).Items.Select(i => i.Id));
        Assert.Equal([lateEvening, atMidnight, beforeMidnight], (await ListAsync("to=2026-03-10")).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task List_PagesTheResults()
    {
        var ids = new List<Guid>();
        for (var day = 1; day <= 5; day++)
        {
            ids.Add(await SeedAsync(null, At(2026, 3, day, 12), "ana"));
        }

        var first = await ListAsync("page=1&pageSize=2");
        var last = await ListAsync("page=3&pageSize=2");
        var clamped = await ListAsync("page=0&pageSize=1000");

        Assert.Equal(5, first.Total);
        Assert.Equal([ids[4], ids[3]], first.Items.Select(i => i.Id));
        Assert.Equal([ids[0]], last.Items.Select(i => i.Id));
        Assert.Equal((1, 100, 5), (clamped.Page, clamped.PageSize, clamped.Items.Count));
    }

    [Fact]
    public async Task List_WithFromAfterTo_ReturnsBadRequest()
    {
        var response = await factory.CreateClient().GetAsync("/api/audit-log?from=2026-03-11&to=2026-03-10");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Json))!;
        Assert.Equal("La fecha inicial no puede ser posterior a la final.", Assert.Single(problem.Errors["from"]));
    }

    [Fact]
    public async Task List_IsOnlyForSuperadmins()
    {
        var dispatcher = await factory.CreateDispatcherClient("kc-dispatcher").GetAsync("/api/audit-log");
        var anonymous = await factory.CreateAnonymousClient().GetAsync("/api/audit-log");

        Assert.Equal(HttpStatusCode.Forbidden, dispatcher.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task TheLogCannotBeEditedOrDeleted(string method)
    {
        var entryId = await SeedAsync(null, At(2026, 3, 1, 12), "ana");

        foreach (var path in new[] { "/api/audit-log", $"/api/audit-log/{entryId}" })
        {
            var response = await factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }
    }

    private static DateTimeOffset At(int year, int month, int day, int hour) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);

    private async Task<ClientResponse> ActivateAsync(string externalId, string name)
    {
        factory.CorporateDirectory.Companies.Add(new CorporateCompany(externalId, name));
        var response = await factory.CreateClient().PostAsJsonAsync("/api/clients", new { externalId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>(Json))!;
    }

    private async Task<Guid> SeedAsync(Guid? companyId, DateTimeOffset occurredAt, string userName, string entityType = "ClientSettings")
    {
        var id = Guid.NewGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Add(new AuditEntry
        {
            Id = id,
            CompanyId = companyId,
            OccurredAt = occurredAt,
            UserName = userName,
            Action = AuditAction.Updated,
            EntityType = entityType,
            EntityId = companyId,
            Summary = "Cambió las reglas de la empresa",
            Before = """{"a":1}""",
            After = """{"a":2}""",
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<List<AuditEntry>> EntriesAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Set<AuditEntry>().AsNoTracking().ToListAsync();
    }

    private async Task<PagedResponse<AuditEntryResponse>> ListAsync(string query)
    {
        var response = await factory.CreateClient().GetAsync($"/api/audit-log?{query}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PagedResponse<AuditEntryResponse>>(Json))!;
    }
}