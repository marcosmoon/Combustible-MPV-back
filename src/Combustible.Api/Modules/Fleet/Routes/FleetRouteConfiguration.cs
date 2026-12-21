using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Locations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Routes;

public class FleetRouteConfiguration : IEntityTypeConfiguration<FleetRoute>
{
    public void Configure(EntityTypeBuilder<FleetRoute> builder)
    {
        builder.ToTable("Routes", t =>
        {
            t.HasCheckConstraint("CK_Routes_DistanceKm", "[DistanceKm] > 0");
            t.HasCheckConstraint("CK_Routes_Name", "LEN([Name]) > 0");
            t.HasCheckConstraint("CK_Routes_EstimatedMinutes", "[EstimatedMinutes] IS NULL OR [EstimatedMinutes] BETWEEN 1 AND 14400");
        });

        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Name).IsRequired().HasMaxLength(100);
        builder.Property(r => r.DistanceKm).HasPrecision(8, 2);
        builder.Property(r => r.DistanceSource).HasConversion<string>().HasMaxLength(10);
        builder.Property(r => r.TollAmount).HasPrecision(10, 2);
        builder.Property(r => r.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(r => r.UpdatedBy).HasMaxLength(100);

        // The database collation is case-insensitive, so this index also rejects names that differ only in case.
        builder.HasIndex(r => new { r.CompanyId, r.Name }).IsUnique();

        // Not unique: the (origin, destination) pair is checked by the service, and older data may repeat it.
        builder.HasIndex(r => new { r.CompanyId, r.OriginId, r.DestinationId });

        builder.HasOne<Location>().WithMany().HasForeignKey(r => r.OriginId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(r => r.DestinationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Client>().WithMany().HasForeignKey(r => r.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}