using Combustible.Api.Modules.Fleet.Locations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Routes;

/// <summary>Where a distance or toll amount came from.</summary>
public enum RouteDataSource
{
    Manual,
    Provider,
    Unknown,
}

/// <summary>An intermediate stop of a route, in order.</summary>
public class RouteStop
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public Guid RouteId { get; init; }

    public int Order { get; init; }

    public Guid LocationId { get; init; }

    public bool Overnight { get; init; }
}

/// <summary>One calculated leg between two consecutive places of a route.</summary>
public class RouteLeg
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public Guid RouteId { get; init; }

    public int Order { get; init; }

    public Guid FromLocationId { get; init; }

    public Guid ToLocationId { get; init; }

    public decimal DistanceKm { get; init; }

    public int Minutes { get; init; }

    public decimal? TollAmount { get; init; }

    public RouteDataSource TollSource { get; init; }
}

public class RouteStopConfiguration : IEntityTypeConfiguration<RouteStop>
{
    public void Configure(EntityTypeBuilder<RouteStop> builder)
    {
        builder.ToTable("RouteStops");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasIndex(s => new { s.RouteId, s.Order }).IsUnique();
        builder.HasOne<FleetRoute>().WithMany().HasForeignKey(s => s.RouteId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Location>().WithMany().HasForeignKey(s => s.LocationId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class RouteLegConfiguration : IEntityTypeConfiguration<RouteLeg>
{
    public void Configure(EntityTypeBuilder<RouteLeg> builder)
    {
        builder.ToTable("RouteLegs");
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.DistanceKm).HasPrecision(8, 2);
        builder.Property(l => l.TollAmount).HasPrecision(10, 2);
        builder.Property(l => l.TollSource).HasConversion<string>().HasMaxLength(10);
        builder.HasIndex(l => new { l.RouteId, l.Order }).IsUnique();
        builder.HasOne<FleetRoute>().WithMany().HasForeignKey(l => l.RouteId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.FromLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.ToLocationId).OnDelete(DeleteBehavior.Restrict);
    }
}