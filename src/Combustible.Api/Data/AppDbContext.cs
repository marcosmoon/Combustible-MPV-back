using Combustible.Api.Common.Auth;
using Combustible.Api.Modules.AuditLog;
using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;
using Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;
using Combustible.Api.Modules.Fleet.Assignments;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Locations;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.FuelLoads;
using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.SourceMonitoring.Sync;
using Combustible.Api.Modules.StationsAndPrices.ReferencePrices;
using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.StationsAndPrices.Stations;
using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, CompanyScope companyScope) : DbContext(options)
{
    public Guid? CurrentCompanyId => companyScope.CompanyId;

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<ClientSettings> ClientSettings => Set<ClientSettings>();

    public DbSet<ReportPeriod> ReportPeriods => Set<ReportPeriod>();

    public DbSet<CompanyUser> CompanyUsers => Set<CompanyUser>();

    public DbSet<FuelType> FuelTypes => Set<FuelType>();

    public DbSet<VehicleModel> VehicleModels => Set<VehicleModel>();

    public DbSet<State> States => Set<State>();

    public DbSet<GeoMunicipality> GeoMunicipalities => Set<GeoMunicipality>();

    public DbSet<FuelStation> FuelStations => Set<FuelStation>();

    public DbSet<FuelPrice> FuelPriceHistory => Set<FuelPrice>();

    public DbSet<ReferencePrice> ReferencePrices => Set<ReferencePrice>();

    public DbSet<ExternalDataSource> ExternalDataSources => Set<ExternalDataSource>();

    public DbSet<DataSyncRun> DataSyncRuns => Set<DataSyncRun>();

    public DbSet<DataSyncError> DataSyncErrors => Set<DataSyncError>();

    public DbSet<DataSyncUpload> DataSyncUploads => Set<DataSyncUpload>();

    public DbSet<VehicleCatalogVersion> VehicleCatalogVersions => Set<VehicleCatalogVersion>();

    public DbSet<VehicleReferenceData> VehicleReferenceData => Set<VehicleReferenceData>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<Location> Locations => Set<Location>();

    public DbSet<FleetRoute> Routes => Set<FleetRoute>();

    public DbSet<RouteStop> RouteStops => Set<RouteStop>();

    public DbSet<RouteLeg> RouteLegs => Set<RouteLeg>();

    public DbSet<Assignment> Assignments => Set<Assignment>();

    public DbSet<FuelLoad> FuelLoads => Set<FuelLoad>();

    public DbSet<LoadCheck> LoadChecks => Set<LoadCheck>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        modelBuilder.Entity<ReportPeriod>().HasQueryFilter(p => p.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<Vehicle>().HasQueryFilter(v => v.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<Driver>().HasQueryFilter(d => d.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<Location>().HasQueryFilter(l => l.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<FleetRoute>().HasQueryFilter(r => r.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<RouteStop>().HasQueryFilter(s => s.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<RouteLeg>().HasQueryFilter(l => l.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<Assignment>().HasQueryFilter(a => a.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<FuelLoad>().HasQueryFilter(l => l.CompanyId == CurrentCompanyId);
        modelBuilder.Entity<LoadCheck>().HasQueryFilter(c => c.CompanyId == CurrentCompanyId);
    }
}