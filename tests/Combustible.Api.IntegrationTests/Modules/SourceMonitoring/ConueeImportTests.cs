using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Combustible.Api.Common.Paging;
using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring;
using Combustible.Api.Modules.SourceMonitoring.Conuee;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests.Modules.SourceMonitoring;

[Collection(IntegrationCollection.Name)]
public class ConueeImportTests(ApiFactory factory) : IAsyncLifetime
{
    private const string RealFile = "catalogo_rendimientos_2026.csv";

    public Task InitializeAsync() => factory.ResetImportedDataAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static ConueeFile BadFile(string fileName = "catalogo_rendimientos_2027.csv") =>
        new(fileName, "https://example.test/bad", Encoding.UTF8.GetBytes("marca,modelo\nA,B\n"));

    private async Task<SyncResult> ImportDirectlyAsync(params ConueeFile[] files)
    {
        factory.Files.Files.Clear();
        factory.Files.Files.AddRange(files);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var run = new DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = ExternalDataSource.ConueeId,
            Status = DataSyncStatus.Running,
            RequestedAt = DateTimeOffset.UtcNow,
        };
        db.Add(run);
        await db.SaveChangesAsync();

        var importer = scope.ServiceProvider.GetServices<ISourceImporter>().Single(i => i.SourceCode == SourceCodes.Conuee);
        var result = await importer.ImportAsync(run.Id, CancellationToken.None);

        // Leave the run terminal, like the processor does, so it does not count as active.
        db.ChangeTracker.Clear();
        await db.Set<DataSyncRun>().Where(r => r.Id == run.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, result.Status));
        return result;
    }

    private async Task<(int Data, int Versions)> CountsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Set<VehicleReferenceData>().CountAsync(), await db.Set<VehicleCatalogVersion>().CountAsync());
    }

    [Fact]
    public async Task Import_SameFileTwice_SecondRunIsNoChangesAndDataIsUnchanged()
    {
        var file = FakeConueeFileSource.Fixture(RealFile);

        var first = await ImportDirectlyAsync(file);
        var afterFirst = await CountsAsync();
        var second = await ImportDirectlyAsync(file);
        var afterSecond = await CountsAsync();

        Assert.Equal(DataSyncStatus.Succeeded, first.Status);
        Assert.Equal(DataSyncStatus.NoChanges, second.Status);
        Assert.Equal(0, second.TotalRows);
        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(1, afterSecond.Versions);
    }

    [Fact]
    public async Task Import_RealFile_KeepsTotalsInvariantAndPersistsEveryNonDiscardedRow()
    {
        var result = await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile));

        Assert.Equal(514, result.TotalRows);
        Assert.Equal(result.TotalRows, result.ImportedCount + result.NotApplicableCount + result.DiscardedCount);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var version = await db.Set<VehicleCatalogVersion>().SingleAsync();
        Assert.Equal(64, version.Sha256.Length);
        Assert.Equal(result.TotalRows, version.TotalRows);
        Assert.Equal(result.ImportedCount, await db.Set<VehicleReferenceData>().CountAsync(d => d.IsApplicable));
        Assert.Equal(result.NotApplicableCount, await db.Set<VehicleReferenceData>().CountAsync(d => !d.IsApplicable));
        Assert.Equal(result.DiscardedCount, await db.Set<DataSyncError>().CountAsync());
    }

    [Fact]
    public async Task Import_InvalidFileAfterValidImport_FailsAndLeavesDataUntouched()
    {
        await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile));
        var before = await CountsAsync();

        var result = await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile), BadFile());

        Assert.Equal(DataSyncStatus.Failed, result.Status);
        Assert.Contains("columnas", result.ErrorMessage);
        Assert.Equal(before, await CountsAsync());
    }

    [Fact]
    public async Task Import_InvalidFileInSameBatch_WritesNothingForAnyFile()
    {
        var result = await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile), BadFile());

        Assert.Equal(DataSyncStatus.Failed, result.Status);
        Assert.Equal((0, 0), await CountsAsync());
    }

    [Fact]
    public async Task Import_WhileAnotherSyncHoldsTheLock_FailsWithLockMessageAndSucceedsAfterRelease()
    {
        await using var holder = new SqlConnection(ApiFactory.ConnectionString);
        await holder.OpenAsync();
        await using var holderTransaction = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var command = holder.CreateCommand())
        {
            command.Transaction = holderTransaction;
            command.CommandText =
                $"DECLARE @r int; EXEC @r = sp_getapplock @Resource = '{ConueeSourceImporter.LockResource}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; SELECT @r";
            var granted = (int)(await command.ExecuteScalarAsync())!;
            Assert.True(granted >= 0, $"The test could not take the lock (sp_getapplock returned {granted}).");
        }

        var blocked = await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile));
        await holderTransaction.RollbackAsync();
        var afterRelease = await ImportDirectlyAsync(FakeConueeFileSource.Fixture(RealFile));

        Assert.Equal(DataSyncStatus.Failed, blocked.Status);
        Assert.Equal(ConueeSourceImporter.LockBusyMessage, blocked.ErrorMessage);
        Assert.Equal(DataSyncStatus.Succeeded, afterRelease.Status);
    }

    [Fact]
    public async Task PostSync_ReturnsAcceptedWithLocationAndWorkerEventuallyFinishesTheRun()
    {
        factory.Files.Files.Add(FakeConueeFileSource.Fixture(RealFile));
        using var workerHost = WithWorker();
        using var client = workerHost.CreateClient();

        var response = await client.PostAsync("/api/external-sources/conuee/sync", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await ReadJsonAsync<RunResponse>(response);
        Assert.Equal($"/api/external-sources/conuee/runs/{accepted.Id}", response.Headers.Location?.OriginalString);
        var finished = await WaitForRunAsync(client, response.Headers.Location!.OriginalString);
        Assert.Equal(DataSyncStatus.Succeeded, finished.Status);
        Assert.Equal(514, finished.TotalRows);
        Assert.Equal(finished.TotalRows, finished.ImportedCount + finished.NotApplicableCount + finished.DiscardedCount);

        var errors = await ReadJsonAsync<PagedResponse<SyncErrorResponse>>(
            await client.GetAsync($"/api/external-sources/conuee/runs/{finished.Id}/errors?pageSize=10"));
        Assert.Equal(finished.DiscardedCount, errors.Total);
        Assert.Equal(10, errors.Items.Count);

        var sources = await ReadJsonAsync<List<ExternalSourceResponse>>(await client.GetAsync("/api/external-sources"));
        Assert.Equal(finished.Id, sources.Single(s => s.Code == "conuee").LastRun?.Id);
    }

    [Fact]
    public async Task PostSync_WhenARunIsActive_ReturnsTheSameRun()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new DataSyncRun
            {
                Id = Guid.NewGuid(),
                ExternalDataSourceId = ExternalDataSource.ConueeId,
                Status = DataSyncStatus.Running,
                RequestedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var first = await ReadJsonAsync<RunResponse>(await client.PostAsync("/api/external-sources/conuee/sync", null));
        var second = await ReadJsonAsync<RunResponse>(await client.PostAsync("/api/external-sources/conuee/sync", null));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(DataSyncStatus.Running, second.Status);
    }

    [Fact]
    public async Task PostSync_UnknownSource_ReturnsNotFoundProblemDetails()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/external-sources/nope/sync", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PostSync_WithDownloadDisabled_ReturnsConflictProblemDetails()
    {
        using var disabledFactory = factory.WithWebHostBuilder(b => b.UseSetting("ExternalSources:Conuee:DownloadEnabled", "false"));
        using var client = disabledFactory.CreateClient();

        var response = await client.PostAsync("/api/external-sources/conuee/sync", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("La descarga automática está deshabilitada; importa el archivo.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_RealFile_ImportsAndSecondUploadIsNoChanges()
    {
        using var workerHost = WithWorker();
        using var client = workerHost.CreateClient();

        var first = await UploadAndWaitAsync(client, RealFile);
        var second = await UploadAndWaitAsync(client, RealFile);

        Assert.Equal(DataSyncStatus.Succeeded, first.Status);
        Assert.Equal((514, 418, 59, 37), (first.TotalRows, first.ImportedCount, first.NotApplicableCount, first.DiscardedCount));
        Assert.Equal(DataSyncStatus.NoChanges, second.Status);
        Assert.Equal(1, (await CountsAsync()).Versions);
    }

    [Theory]
    [InlineData("catalogo.csv", "marca,modelo\nA,B")]
    [InlineData("catalogo_rendimientos_2026.txt", "marca,modelo\nA,B")]
    [InlineData("catalogo_rendimientos_2026.csv", "")]
    public async Task Upload_InvalidFile_ReturnsBadRequestProblemDetails(string fileName, string content)
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/external-sources/conuee/uploads", MultipartFile(fileName, Encoding.UTF8.GetBytes(content)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((0, 0), await CountsAsync());
    }

    [Fact]
    public async Task Upload_WithInvalidContent_RunFailsAndStoresNothing()
    {
        using var workerHost = WithWorker();
        using var client = workerHost.CreateClient();

        var response = await client.PostAsync(
            "/api/external-sources/conuee/uploads",
            MultipartFile("catalogo_rendimientos_2026.csv", Encoding.UTF8.GetBytes("marca,modelo\nA,B\n")));
        var run = await WaitForRunAsync(client, response.Headers.Location!.OriginalString);

        Assert.Equal(DataSyncStatus.Failed, run.Status);
        Assert.Equal((0, 0), await CountsAsync());
    }

    [Fact]
    public async Task Sync_WhenSavingFailsAfterStaging_RunEndsFailedAndNothingIsPersisted()
    {
        // The same file twice stages two versions with the same (Year, Sha256), so SaveChanges violates the unique index.
        factory.Files.Files.Add(FakeConueeFileSource.Fixture(RealFile));
        factory.Files.Files.Add(FakeConueeFileSource.Fixture(RealFile));
        using var workerHost = WithWorker();
        using var client = workerHost.CreateClient();

        var response = await client.PostAsync("/api/external-sources/conuee/sync", null);
        var run = await WaitForRunAsync(client, response.Headers.Location!.OriginalString);

        Assert.Equal(DataSyncStatus.Failed, run.Status);
        Assert.False(string.IsNullOrEmpty(run.ErrorMessage));
        Assert.NotNull(run.FinishedAt);
        Assert.Equal((0, 0), await CountsAsync());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Set<DataSyncError>().CountAsync());
    }

    [Fact]
    public async Task Startup_MarksRunsLeftRunningAsFailed_AndANewUploadIsNotBlocked()
    {
        var staleId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Add(new DataSyncRun
            {
                Id = staleId,
                ExternalDataSourceId = ExternalDataSource.ConueeId,
                Status = DataSyncStatus.Running,
                RequestedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        using var restarted = WithWorker();
        using var client = restarted.CreateClient();
        var stale = await WaitForRunAsync(client, $"/api/external-sources/conuee/runs/{staleId}");

        Assert.Equal(DataSyncStatus.Failed, stale.Status);
        Assert.Equal("Interrumpida: el servicio se detuvo durante la sincronización.", stale.ErrorMessage);
        Assert.NotNull(stale.FinishedAt);
        var upload = await UploadAndWaitAsync(client, RealFile);
        Assert.NotEqual(staleId, upload.Id);
        Assert.Equal(DataSyncStatus.Succeeded, upload.Status);
    }

    [Fact]
    public async Task Upload_ParallelRequests_CreateExactlyOneActiveRun()
    {
        using var client = factory.CreateClient();
        var bytes = FakeConueeFileSource.Fixture(RealFile).Content;

        var responses = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => client.PostAsync("/api/external-sources/conuee/uploads", MultipartFile(RealFile, bytes))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activeRuns = await db.Set<DataSyncRun>()
            .CountAsync(r => r.Status == DataSyncStatus.Requested || r.Status == DataSyncStatus.Running);
        Assert.Equal(1, activeRuns);
    }

    [Fact]
    public async Task Upload_ToUnknownSource_ReturnsNotFound()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/external-sources/nope/uploads", MultipartFile(RealFile, [1]));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>A host with the background sync worker running; the shared factory has it disabled.</summary>
    private WebApplicationFactory<Program> WithWorker() =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddHostedService<SyncWorker>()));

    private static MultipartFormDataContent MultipartFile(string fileName, byte[] content)
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(content), "file", fileName);
        return form;
    }

    private static async Task<RunResponse> UploadAndWaitAsync(HttpClient client, string fixtureName)
    {
        var bytes = FakeConueeFileSource.Fixture(fixtureName).Content;
        var response = await client.PostAsync("/api/external-sources/conuee/uploads", MultipartFile(fixtureName, bytes));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return await WaitForRunAsync(client, response.Headers.Location!.OriginalString);
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web.WithStringEnums())
            ?? throw new InvalidOperationException($"Empty body: {json}");
    }

    private static async Task<RunResponse> WaitForRunAsync(HttpClient client, string location)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var run = await ReadJsonAsync<RunResponse>(await client.GetAsync(location));
            if (run.Status is DataSyncStatus.Succeeded or DataSyncStatus.NoChanges or DataSyncStatus.Failed)
            {
                return run;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Run still {run.Status} after 30s");
            await Task.Delay(200);
        }
    }
}

internal static class JsonOptionsExtensions
{
    public static JsonSerializerOptions WithStringEnums(this JsonSerializerOptions options) =>
        new(options) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
}