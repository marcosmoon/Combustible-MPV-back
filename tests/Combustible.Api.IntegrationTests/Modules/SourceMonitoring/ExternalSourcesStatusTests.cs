using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.SourceMonitoring;

[Collection(IntegrationCollection.Name)]
public class ExternalSourcesStatusTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public Task InitializeAsync() => factory.ResetImportedDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task List_SeparatesLastRunFromLastSuccessAndShowsTheDataDate()
    {
        var successId = Guid.NewGuid();
        var noChangesId = Guid.NewGuid();
        var failedId = Guid.NewGuid();
        var conueeRunId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AddRange(
                new DataSyncRun
                {
                    Id = successId,
                    ExternalDataSourceId = ExternalDataSource.CneId,
                    Status = DataSyncStatus.Succeeded,
                    RequestedAt = new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero),
                    FinishedAt = new DateTimeOffset(2026, 12, 7, 2, 30, 0, TimeSpan.Zero),
                },
                new DataSyncRun
                {
                    Id = noChangesId,
                    ExternalDataSourceId = ExternalDataSource.CneId,
                    Status = DataSyncStatus.NoChanges,
                    RequestedAt = new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero),
                    FinishedAt = new DateTimeOffset(2026, 12, 8, 1, 5, 0, TimeSpan.Zero),
                },
                new DataSyncRun
                {
                    Id = failedId,
                    ExternalDataSourceId = ExternalDataSource.CneId,
                    Status = DataSyncStatus.Failed,
                    RequestedAt = new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero),
                    ErrorMessage = "No se pudo descargar places.xml",
                },
                new DataSyncRun
                {
                    Id = conueeRunId,
                    ExternalDataSourceId = ExternalDataSource.ConueeId,
                    Status = DataSyncStatus.Succeeded,
                    RequestedAt = new DateTimeOffset(2026, 12, 7, 4, 0, 0, TimeSpan.Zero),
                    FinishedAt = new DateTimeOffset(2026, 12, 7, 4, 5, 0, TimeSpan.Zero),
                },
                new VehicleCatalogVersion
                {
                    Id = Guid.NewGuid(),
                    Year = 2026,
                    Sha256 = new string('a', 64),
                    SourceUrl = "https://example.test/catalogo_rendimientos_2026.csv",
                    FileName = "catalogo_rendimientos_2026.csv",
                    ImportedAt = new DateTimeOffset(2026, 12, 7, 4, 5, 0, TimeSpan.Zero),
                    DataSyncRunId = conueeRunId,
                });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var sources = await client.GetFromJsonAsync<List<ExternalSourceResponse>>("/api/external-sources", Json);

        var cne = Assert.Single(sources!, s => s.Code == SourceCodes.Cne);
        Assert.Equal(failedId, cne.LastRun?.Id);
        Assert.Equal(noChangesId, cne.LastSuccess?.Id);
        Assert.Equal(new DateOnly(2026, 12, 6), cne.PublishedOn);
        Assert.Equal(new TimeOnly(19, 0), cne.DailyAt);
        Assert.True(cne.CanDownload);
        Assert.False(cne.CanUpload);

        var conuee = Assert.Single(sources!, s => s.Code == SourceCodes.Conuee);
        Assert.Equal(conueeRunId, conuee.LastSuccess?.Id);
        Assert.Equal(2026, conuee.CatalogYear);
        Assert.Null(conuee.PublishedOn);
        Assert.Null(conuee.DailyAt);
        Assert.True(conuee.CanUpload);

        Assert.DoesNotContain(sources!, s => s.Code == SourceCodes.InegiMgn);
    }

    [Fact]
    public async Task List_SourceWithoutRuns_ReturnsNullsAndStaysVisible()
    {
        using var client = factory.CreateClient();
        var sources = await client.GetFromJsonAsync<List<ExternalSourceResponse>>("/api/external-sources", Json);

        var conuee = Assert.Single(sources!, s => s.Code == SourceCodes.Conuee);
        Assert.Null(conuee.LastRun);
        Assert.Null(conuee.LastSuccess);
        Assert.Null(conuee.CatalogYear);
    }

    [Fact]
    public async Task List_OlderCatalogImportedLater_KeepsTheNewestCatalogYear()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var (year, importedOn) in new[] { (Year: 2026, ImportedOn: 6), (Year: 2025, ImportedOn: 7) })
            {
                var runId = Guid.NewGuid();
                var importedAt = new DateTimeOffset(2026, 12, importedOn, 4, 0, 0, TimeSpan.Zero);
                db.AddRange(
                    new DataSyncRun
                    {
                        Id = runId,
                        ExternalDataSourceId = ExternalDataSource.ConueeId,
                        Status = DataSyncStatus.Succeeded,
                        RequestedAt = importedAt,
                        FinishedAt = importedAt,
                    },
                    new VehicleCatalogVersion
                    {
                        Id = Guid.NewGuid(),
                        Year = year,
                        Sha256 = new string(year == 2026 ? 'a' : 'b', 64),
                        SourceUrl = $"https://example.test/catalogo_rendimientos_{year}.csv",
                        FileName = $"catalogo_rendimientos_{year}.csv",
                        ImportedAt = importedAt,
                        DataSyncRunId = runId,
                    });
            }

            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var sources = await client.GetFromJsonAsync<List<ExternalSourceResponse>>("/api/external-sources", Json);

        var conuee = Assert.Single(sources!, s => s.Code == SourceCodes.Conuee);
        Assert.Equal(2026, conuee.CatalogYear);
    }

    [Fact]
    public async Task List_CneWithOnlyNoChanges_LeavesTheCutDateEmpty()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new DataSyncRun
            {
                Id = Guid.NewGuid(),
                ExternalDataSourceId = ExternalDataSource.CneId,
                Status = DataSyncStatus.NoChanges,
                RequestedAt = new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero),
                FinishedAt = new DateTimeOffset(2026, 12, 8, 1, 5, 0, TimeSpan.Zero),
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var sources = await client.GetFromJsonAsync<List<ExternalSourceResponse>>("/api/external-sources", Json);

        var cne = Assert.Single(sources!, s => s.Code == SourceCodes.Cne);
        Assert.NotNull(cne.LastSuccess);
        Assert.Null(cne.PublishedOn);
    }

    [Fact]
    public async Task Errors_OfTheLastRun_IncludeTheRecordAndTheReason()
    {
        var runId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new DataSyncRun
            {
                Id = runId,
                ExternalDataSourceId = ExternalDataSource.ConueeId,
                Status = DataSyncStatus.Succeeded,
                RequestedAt = new DateTimeOffset(2026, 12, 7, 4, 0, 0, TimeSpan.Zero),
                FinishedAt = new DateTimeOffset(2026, 12, 7, 4, 5, 0, TimeSpan.Zero),
                DiscardedCount = 2,
            });
            db.AddRange(
                new DataSyncError
                {
                    Id = Guid.NewGuid(),
                    DataSyncRunId = runId,
                    FileName = "catalogo_rendimientos_2026.csv",
                    RowNumber = 12,
                    Reason = "Registro inválido",
                    RawLine = "A,B",
                },
                new DataSyncError
                {
                    Id = Guid.NewGuid(),
                    DataSyncRunId = runId,
                    FileName = "catalogo_rendimientos_2026.csv",
                    RowNumber = 40,
                    Reason = "Duplicado",
                    RawLine = "A,B",
                });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var errors = await client.GetFromJsonAsync<PagedErrors>(
            $"/api/external-sources/conuee/runs/{runId}/errors?pageSize=10", Json);

        Assert.Equal(2, errors!.Total);
        Assert.Collection(
            errors.Items,
            e =>
            {
                Assert.Equal("catalogo_rendimientos_2026.csv", e.FileName);
                Assert.Equal(12, e.RowNumber);
                Assert.Equal("Registro inválido", e.Reason);
            },
            e =>
            {
                Assert.Equal(40, e.RowNumber);
                Assert.Equal("Duplicado", e.Reason);
            });
    }

    private sealed record PagedErrors(IReadOnlyList<SyncErrorResponse> Items, int Page, int PageSize, int Total);
}