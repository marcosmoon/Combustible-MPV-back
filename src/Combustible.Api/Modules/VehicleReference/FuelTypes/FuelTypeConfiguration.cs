using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.VehicleReference.FuelTypes;

public class FuelTypeConfiguration : IEntityTypeConfiguration<FuelType>
{
    public void Configure(EntityTypeBuilder<FuelType> builder)
    {
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Name).IsRequired().HasMaxLength(20);
        builder.Property(f => f.CneCode).IsRequired().HasMaxLength(20);

        builder.HasIndex(f => f.Name).IsUnique();
        builder.HasIndex(f => f.CneCode).IsUnique();

        builder.HasData(
            new FuelType { Id = FuelType.MagnaId, Name = "Magna", CneCode = "regular" },
            new FuelType { Id = FuelType.PremiumId, Name = "Premium", CneCode = "premium" },
            new FuelType { Id = FuelType.DieselId, Name = "Diésel", CneCode = "diesel" });
    }
}