using Combustible.Api.Modules.VehicleReference.CatalogImport;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.VehicleReference.VehicleModels;

public class VehicleModelConfiguration : IEntityTypeConfiguration<VehicleModel>
{
    public void Configure(EntityTypeBuilder<VehicleModel> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_VehicleModels_TankLiters", "[TankLiters] > 0");
            t.HasCheckConstraint("CK_VehicleModels_CombinedKmPerLiter", "[CombinedKmPerLiter] > 0");
            t.HasCheckConstraint("CK_VehicleModels_ConueeHasReference", "[Origin] <> 'Conuee' OR [VehicleReferenceDataId] IS NOT NULL");
        });

        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Brand).IsRequired().HasMaxLength(100);
        builder.Property(m => m.Model).IsRequired().HasMaxLength(200);
        builder.Property(m => m.CombinedKmPerLiter).HasPrecision(6, 2);
        builder.Property(m => m.TankLiters).HasPrecision(7, 2);
        builder.Property(m => m.Origin).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(m => m.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(m => new { m.Brand, m.Model, m.Year, m.FuelTypeId }).IsUnique();

        builder.HasOne<FuelType>().WithMany().HasForeignKey(m => m.FuelTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<VehicleReferenceData>().WithMany().HasForeignKey(m => m.VehicleReferenceDataId).OnDelete(DeleteBehavior.Restrict);
    }
}