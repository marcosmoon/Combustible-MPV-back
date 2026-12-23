using System.Net;

using Combustible.Api.Data;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;

using Microsoft.Extensions.DependencyInjection;

namespace Combustible.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
public class HealthTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetImportedDataAsync();

    public Task DisposeAsync() => factory.ResetImportedDataAsync();

    [Fact]
    public async Task Health_WithDatabaseAndARecentSync_IsHealthyWithoutSignIn()
    {
        await SeedRunAsync(DataSyncStatus.Succeeded, hoursAgo: 1);

        await AssertHealthAsync("Healthy");
    }

    [Theory]
    [InlineData(DataSyncStatus.Failed, 1)]
    [InlineData(DataSyncStatus.Succeeded, 49)]
    public async Task Health_WithAFailedOrOldSync_IsDegraded(DataSyncStatus status, int hoursAgo)
    {
        await SeedRunAsync(status, hoursAgo);

        await AssertHealthAsync("Degraded");
    }

    [Fact]
    public async Task Health_WhenTheSourceRecovered_IsHealthyAgain()
    {
        await SeedRunAsync(DataSyncStatus.Failed, hoursAgo: 2);
        await SeedRunAsync(DataSyncStatus.NoChanges, hoursAgo: 1);

        await AssertHealthAsync("Healthy");
    }

    private async Task AssertHealthAsync(string expected)
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadAsStringAsync());
    }

    private async Task SeedRunAsync(DataSyncStatus status, int hoursAgo)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Add(new DataSyncRun
        {
            Id = Guid.NewGuid(),
            ExternalDataSourceId = ExternalDataSource.CneId,
            Status = status,
            RequestedAt = DateTimeOffset.UtcNow.AddHours(-hoursAgo),
            Trigger = SyncTrigger.Manual,
        });
        await db.SaveChangesAsync();
    }
}