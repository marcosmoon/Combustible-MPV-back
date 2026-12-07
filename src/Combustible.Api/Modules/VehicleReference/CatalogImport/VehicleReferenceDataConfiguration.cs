using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public class VehicleReferenceDataConfiguration : IEntityTypeConfiguration<VehicleReferenceData>
{
    public void Configure(EntityTypeBuilder<VehicleReferenceData> builder)
    {
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Brand).IsRequired().HasMaxLength(100);
        builder.Property(d => d.Model).IsRequired().HasMaxLength(200);
        builder.Property(d => d.FuelTypeText).IsRequired().HasMaxLength(50);
        builder.Property(d => d.CombinedKmPerLiter).HasPrecision(6, 2);
        builder.Property(d => d.NotApplicableReason).HasMaxLength(30);

        builder.HasOne<VehicleCatalogVersion>()
            .WithMany()
            .HasForeignKey(d => d.VehicleCatalogVersionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => new { d.Year, d.Brand, d.Model });
    }
}