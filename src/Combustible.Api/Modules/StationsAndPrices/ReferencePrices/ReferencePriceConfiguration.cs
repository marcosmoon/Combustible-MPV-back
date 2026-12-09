using Combustible.Api.Modules.StationsAndPrices.States;
using Combustible.Api.Modules.VehicleReference.FuelTypes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.StationsAndPrices.ReferencePrices;

public class ReferencePriceConfiguration : IEntityTypeConfiguration<ReferencePrice>
{
    public void Configure(EntityTypeBuilder<ReferencePrice> builder)
    {
        builder.ToTable("ReferencePrices", t => t.HasCheckConstraint("CK_ReferencePrices_Price", "[Price] > 0"));
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Price).HasPrecision(9, 3);
        builder.Property(p => p.Origin).HasConversion<string>().HasMaxLength(20);

        builder.HasOne<State>()
            .WithMany()
            .HasForeignKey(p => p.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FuelType>()
            .WithMany()
            .HasForeignKey(p => p.FuelTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.StateId, p.FuelTypeId, p.CutoffDate }).IsUnique();
        builder.HasIndex(p => p.CutoffDate);
    }
}