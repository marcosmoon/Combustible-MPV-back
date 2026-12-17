using Combustible.Api.Modules.ClientsAndAccess.Clients;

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
        });

        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Name).IsRequired().HasMaxLength(100);
        builder.Property(r => r.Origin).IsRequired().HasMaxLength(150);
        builder.Property(r => r.Destination).IsRequired().HasMaxLength(150);
        builder.Property(r => r.DistanceKm).HasPrecision(8, 2);
        builder.Property(r => r.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(r => r.UpdatedBy).HasMaxLength(100);

        // The database collation is case-insensitive, so this index also rejects names that differ only in case.
        builder.HasIndex(r => new { r.CompanyId, r.Name }).IsUnique();

        builder.HasOne<Client>().WithMany().HasForeignKey(r => r.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}