using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;

namespace Combustible.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<FuelType> FuelTypes => Set<FuelType>();

    public DbSet<State> States => Set<State>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}