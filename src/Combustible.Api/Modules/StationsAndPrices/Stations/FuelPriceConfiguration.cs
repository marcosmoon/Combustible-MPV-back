using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public class FuelPriceConfiguration : IEntityTypeConfiguration<FuelPrice>
{
    public void Configure(EntityTypeBuilder<FuelPrice> builder)
    {
        builder.ToTable("FuelPriceHistory", t => t.HasCheckConstraint("CK_FuelPriceHistory_Price", "[Price] > 0"));
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Price).HasPrecision(9, 3);

        builder.HasOne<FuelStation>()
            .WithMany()
            .HasForeignKey(p => p.FuelStationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FuelType>()
            .WithMany()
            .HasForeignKey(p => p.FuelTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.FuelStationId, p.FuelTypeId, p.EffectiveAt }).IsDescending(false, false, true).IsUnique();
    }
}