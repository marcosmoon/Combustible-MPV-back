using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Locations;

public class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("Locations", t => t.HasCheckConstraint("CK_Locations_Name", "LEN([Name]) > 0"));

        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Name).IsRequired().HasMaxLength(150);
        builder.Property(l => l.State).HasMaxLength(100);
        builder.Property(l => l.Municipality).HasMaxLength(100);
        builder.Property(l => l.Address).HasMaxLength(250);
        builder.Property(l => l.Latitude).HasPrecision(9, 6);
        builder.Property(l => l.Longitude).HasPrecision(9, 6);
        builder.Property(l => l.PlaceId).HasMaxLength(300);
        builder.Property(l => l.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(l => l.UpdatedBy).HasMaxLength(100);

        // The database collation is case-insensitive, so this index also rejects names that differ only in case.
        builder.HasIndex(l => new { l.CompanyId, l.Name }).IsUnique();

        builder.HasOne<Client>().WithMany().HasForeignKey(l => l.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}