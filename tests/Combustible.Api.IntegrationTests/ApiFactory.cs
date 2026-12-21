using Combustible.Api.Common.Auth;
using Combustible.Api.Data;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.ClientsAndAccess.Corporate;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.SourceMonitoring.Cne;
using Combustible.Api.Modules.SourceMonitoring.Conuee;
using Combustible.Api.Modules.StationsAndPrices.PriceImport;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Combustible.Api.IntegrationTests;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Local SQL Server by default; CI points it elsewhere with TEST_SQL_CONNECTION.</summary>
    public static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION")
        ?? "Server=.;Database=CombustibleDB_Tests;Trusted_Connection=True;TrustServerCertificate=True";

    public FakeConueeFileSource Files { get; } = new();

    public FakeCneFileSource CneSource { get; } = new();

    public FakeRouteProvider RouteProvider { get; } = new();

    public FakeCorporateDirectory CorporateDirectory { get; } = new();

    public FakeIdentityProviderAdmin IdentityProvider { get; } = new();

    /// <summary>A client without credentials (no test user headers).</summary>
    public HttpClient CreateAnonymousClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Remove(TestAuthHandler.RolesHeader);
        client.DefaultRequestHeaders.Remove(TestAuthHandler.SubjectHeader);
        return client;
    }

    /// <summary>A client signed in as a dispatcher with the given token <c>sub</c>.</summary>
    public HttpClient CreateDispatcherClient(string subject)
    {
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, Roles.Dispatcher);
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject);
        return client;
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options;
        await using var db = new AppDbContext(options, new CompanyScope());
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task ResetImportedDataAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<LoadCheck>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<FuelLoad>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.Fleet.Assignments.Assignment>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Driver>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Vehicle>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.VehicleReference.VehicleModels.VehicleModel>().ExecuteDeleteAsync();
        await db.Set<VehicleReferenceData>().ExecuteDeleteAsync();
        await db.Set<ReferencePrice>().ExecuteDeleteAsync();
        await db.Set<FuelPrice>().ExecuteDeleteAsync();
        await db.Set<FuelStation>().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.StationsAndPrices.States.GeoMunicipality>().ExecuteDeleteAsync();
        await db.Set<VehicleCatalogVersion>().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.SourceMonitoring.Sync.DataSyncError>().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.SourceMonitoring.Sync.DataSyncRun>().ExecuteDeleteAsync();
        Files.Files.Clear();
        CneSource.Files = null;
    }

    public async Task ResetClientDataAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<LoadCheck>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<FuelLoad>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Combustible.Api.Modules.Fleet.Assignments.Assignment>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<FleetRoute>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<Location>().IgnoreQueryFilters().ExecuteDeleteAsync();
        await db.Set<AuditEntry>().ExecuteDeleteAsync();
        await db.Set<CompanyUser>().ExecuteDeleteAsync();
        await db.Set<ClientSettings>().ExecuteDeleteAsync();
        await db.Set<Client>().ExecuteDeleteAsync();
        CorporateDirectory.Companies.Clear();
        CorporateDirectory.Users.Clear();
        CorporateDirectory.Cards.Clear();
        CorporateDirectory.Unavailable = false;
        IdentityProvider.Reset();
    }

    /// <summary>By default every client is signed in as a superadmin.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add(TestAuthHandler.RolesHeader, Roles.Superadmin);
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "test-superadmin");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("ExternalSources:Conuee:DownloadEnabled", "true");
        builder.UseSetting("ExternalSources:Cne:DownloadEnabled", "true");
        builder.UseSetting("ExternalSources:PollingInterval", "00:00:00.200");
        builder.ConfigureTestServices(services =>
        {
            // The background worker is off by default so tests control when runs are processed.
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IConueeFileSource>();
            services.AddSingleton<IConueeFileSource>(Files);
            services.RemoveAll<ICneFileSource>();
            services.AddSingleton<ICneFileSource>(CneSource);
            services.RemoveAll<Combustible.Api.Modules.Fleet.RouteProvider.IRouteProvider>();
            services.AddSingleton<Combustible.Api.Modules.Fleet.RouteProvider.IRouteProvider>(RouteProvider);
            services.RemoveAll<ICorporateDirectory>();
            services.AddSingleton<ICorporateDirectory>(CorporateDirectory);
            services.RemoveAll<IIdentityProviderAdmin>();
            services.AddSingleton<IIdentityProviderAdmin>(IdentityProvider);
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        });
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();
}

public sealed class FakeConueeFileSource : IConueeFileSource
{
    public List<ConueeFile> Files { get; } = [];

    public Task<IReadOnlyList<ConueeFile>> GetFilesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ConueeFile>>([.. Files]);

    public static ConueeFile Fixture(string fileName) => new(
        fileName,
        $"https://example.test/{fileName}",
        File.ReadAllBytes(Path.Combine("Fixtures", "Conuee", fileName)));
}

public sealed class FakeCneFileSource : ICneFileSource
{
    public CneFiles? Files { get; set; }

    public Task<CneFiles> GetFilesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Files ?? throw new InvalidOperationException("No CNE files were set up."));
}

public sealed class FakeCorporateDirectory : ICorporateDirectory
{
    public List<CorporateCompany> Companies { get; } = [];

    /// <summary>Users by company external id.</summary>
    public Dictionary<string, List<CorporateUser>> Users { get; } = [];

    /// <summary>Cards by company external id.</summary>
    public Dictionary<string, List<CorporateCard>> Cards { get; } = [];

    public bool Unavailable { get; set; }

    public Task<IReadOnlyList<CorporateCompany>> ListCompaniesAsync(CancellationToken cancellationToken) =>
        Unavailable
            ? throw new CorporateDirectoryUnavailableException()
            : Task.FromResult<IReadOnlyList<CorporateCompany>>([.. Companies]);

    public Task<IReadOnlyList<CorporateUser>> ListUsersAsync(string companyExternalId, CancellationToken cancellationToken) =>
        Unavailable
            ? throw new CorporateDirectoryUnavailableException()
            : Task.FromResult<IReadOnlyList<CorporateUser>>(Users.TryGetValue(companyExternalId, out var users) ? [.. users] : []);

    public Task<IReadOnlyList<CorporateCard>> ListCardsAsync(string companyExternalId, CancellationToken cancellationToken) =>
        Unavailable
            ? throw new CorporateDirectoryUnavailableException()
            : Task.FromResult<IReadOnlyList<CorporateCard>>(Cards.TryGetValue(companyExternalId, out var cards) ? [.. cards] : []);
}