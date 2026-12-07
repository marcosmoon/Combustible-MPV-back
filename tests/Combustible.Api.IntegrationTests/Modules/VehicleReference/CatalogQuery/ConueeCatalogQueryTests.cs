using System.Net;
using System.Text.Json;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.CatalogQuery;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.VehicleReference.CatalogQuery;

[Collection(IntegrationCollection.Name)]
public class ConueeCatalogQueryTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    private Guid oldVersionId;
    private Guid latestVersionId;
    private Guid otherYearVersionId;

    public async Task InitializeAsync()
    {
        await factory.ResetImportedDataAsync();
        var runId = await CreateRunAsync();
        oldVersionId = await AddVersionAsync(runId, 2026, DateTimeOffset.UtcNow.AddDays(-2), "old.csv", ("Acura", "ADX", 16.0m), ("Ford", "Fiesta", 14.5m));
        latestVersionId = await AddVersionAsync(runId, 2026, DateTimeOffset.UtcNow.AddDays(-1), "new.csv", ("Acura", "ADX", 17.0m), ("Tesla", "Model 3", null), ("Ford", "Focus", 15.0m));
        otherYearVersionId = await AddVersionAsync(runId, 2025, DateTimeOffset.UtcNow.AddDays(-3), "2025.csv", ("Acura", "RDX", 12.0m));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> CreateRunAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var run = new Combustible.Api.Modules.SourceMonitoring.Sync.DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = Combustible.Api.Modules.SourceMonitoring.ExternalSources.ExternalDataSource.ConueeId,
            Status = Combustible.Api.Modules.SourceMonitoring.Sync.DataSyncStatus.Succeeded,
            RequestedAt = DateTimeOffset.UtcNow,
        };
        db.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    private async Task<Guid> AddVersionAsync(Guid runId, int year, DateTimeOffset importedAt, string fileName, params (string Brand, string Model, decimal? Km)[] rows)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var versionId = Guid.NewGuid();
        db.Add(new VehicleCatalogVersion
        {
            Id = versionId,
            Year = year,
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            SourceUrl = "upload",
            FileName = fileName,
            ImportedAt = importedAt,
            DataSyncRunId = runId,
            TotalRows = rows.Length,
            ImportedCount = rows.Count(r => r.Km is not null),
            NotApplicableCount = rows.Count(r => r.Km is null),
        });
        foreach (var (brand, model, km) in rows)
        {
            db.Add(new VehicleReferenceData
            {
                Id = Guid.NewGuid(),
                VehicleCatalogVersionId = versionId,
                Year = year,
                Brand = brand,
                Model = model,
                FuelTypeText = km is null ? "Eléctrico" : "Gasolina",
                CombinedKmPerLiter = km,
                IsApplicable = km is not null,
                NotApplicableReason = km is null ? "Eléctrico" : null,
            });
        }

        await db.SaveChangesAsync();
        return versionId;
    }

    private async Task<PagedResponse<CatalogItemResponse>> GetPageAsync(string query)
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/conuee-catalog" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonSerializer.Deserialize<PagedResponse<CatalogItemResponse>>(await response.Content.ReadAsStringAsync(), Json)!;
    }

    [Fact]
    public async Task List_ByDefault_ReturnsOnlyRowsOfTheLatestVersionOfEachYearOrderedByBrandAndModel()
    {
        var page = await GetPageAsync(string.Empty);

        Assert.Equal(4, page.Total);
        Assert.Equal(
            [("Acura", "ADX", latestVersionId), ("Acura", "RDX", otherYearVersionId), ("Ford", "Focus", latestVersionId), ("Tesla", "Model 3", latestVersionId)],
            page.Items.Select(i => (i.Brand, i.Model, i.VersionId)));
        var adx = page.Items[0];
        Assert.Equal((2026, 17.0m, "new.csv", "upload"), (adx.Year, adx.CombinedKmPerLiter, adx.VersionFileName, adx.VersionSourceUrl));
    }

    [Fact]
    public async Task List_WithYear_FiltersByYear()
    {
        var page = await GetPageAsync("?year=2025");

        var item = Assert.Single(page.Items);
        Assert.Equal("RDX", item.Model);
    }

    [Fact]
    public async Task List_WithVersionId_ReturnsThatHistoricalVersionOnly()
    {
        var page = await GetPageAsync($"?versionId={oldVersionId}");

        Assert.Equal(2, page.Total);
        Assert.All(page.Items, i => Assert.Equal(oldVersionId, i.VersionId));
    }

    [Fact]
    public async Task List_WithUnknownVersionId_ReturnsNotFoundProblemDetails()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/conuee-catalog?versionId={Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("acura", 2)]
    [InlineData("%20MODEL%20", 1)]
    [InlineData("foc", 1)]
    [InlineData("%20%20", 4)]
    [InlineData("zzz", 0)]
    public async Task List_WithSearch_MatchesBrandOrModelIgnoringCaseAndSpaces(string search, int expected)
    {
        var page = await GetPageAsync($"?search={search}");

        Assert.Equal(expected, page.Total);
    }

    [Fact]
    public async Task List_WithApplicableFilter_SeparatesApplicableFromNotApplicable()
    {
        var notApplicable = await GetPageAsync("?applicable=false");
        var applicable = await GetPageAsync("?applicable=true");

        Assert.Equal("Tesla", Assert.Single(notApplicable.Items).Brand);
        Assert.Equal(3, applicable.Total);
    }

    [Fact]
    public async Task List_Paging_ReturnsTotalsAndClampsPageSize()
    {
        var second = await GetPageAsync("?page=2&pageSize=3");
        var clamped = await GetPageAsync("?pageSize=1000");

        Assert.Equal((4, 2, 3), (second.Total, second.Page, second.PageSize));
        Assert.Equal("Tesla", Assert.Single(second.Items).Brand);
        Assert.Equal(100, clamped.PageSize);
    }

    [Fact]
    public async Task Versions_AreOrderedAndFlagOnlyTheNewestOfEachYearAsLatest()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/conuee-catalog/versions");
        var versions = JsonSerializer.Deserialize<List<CatalogVersionResponse>>(await response.Content.ReadAsStringAsync(), Json)!;

        Assert.Equal(
            [(latestVersionId, true), (oldVersionId, false), (otherYearVersionId, true)],
            versions.Select(v => (v.Id, v.IsLatestForYear)));
        Assert.Equal((3, 2, 1), (versions[0].TotalRows, versions[0].ImportedCount, versions[0].NotApplicableCount));
    }
}