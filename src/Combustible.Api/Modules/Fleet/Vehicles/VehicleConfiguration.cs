using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.VehicleReference.FuelTypes;
using Combustible.Api.Modules.VehicleReference.VehicleModels;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Vehicles;

public class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Vehicles_TankLiters", "[TankLiters] > 0");
            t.HasCheckConstraint("CK_Vehicles_CombinedKmPerLiter", "[CombinedKmPerLiter] > 0");
            t.HasCheckConstraint("CK_Vehicles_KmPerDay", "[KmPerDay] IS NULL OR [KmPerDay] > 0");
            t.HasCheckConstraint("CK_Vehicles_Plate", "LEN([Plate]) > 0");
        });

        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.Property(v => v.Plate).IsRequired().HasMaxLength(20);
        builder.Property(v => v.TankLiters).HasPrecision(7, 2);
        builder.Property(v => v.CombinedKmPerLiter).HasPrecision(6, 2);
        builder.Property(v => v.KmPerDay).HasPrecision(8, 2);
        builder.Property(v => v.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(v => v.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(v => new { v.CompanyId, v.Plate }).IsUnique();

        builder.HasOne<Client>().WithMany().HasForeignKey(v => v.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<VehicleModel>().WithMany().HasForeignKey(v => v.VehicleModelId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FuelType>().WithMany().HasForeignKey(v => v.FuelTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}