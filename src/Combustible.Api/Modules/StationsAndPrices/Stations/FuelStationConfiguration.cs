using Combustible.Api.Modules.StationsAndPrices.States;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.StationsAndPrices.Stations;

public class FuelStationConfiguration : IEntityTypeConfiguration<FuelStation>
{
    public void Configure(EntityTypeBuilder<FuelStation> builder)
    {
        builder.ToTable("FuelStations");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.PlaceId).HasMaxLength(FuelStation.PlaceIdMaxLength);
        builder.Property(s => s.CreId).HasMaxLength(FuelStation.CreIdMaxLength);
        builder.Property(s => s.Name).IsRequired().HasMaxLength(FuelStation.NameMaxLength);
        builder.Property(s => s.Latitude).HasPrecision(9, 6);
        builder.Property(s => s.Longitude).HasPrecision(9, 6);
        builder.Property(s => s.Origin).HasConversion<string>().HasMaxLength(10);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(s => s.UpdatedBy).HasMaxLength(100);

        builder.HasOne<State>()
            .WithMany()
            .HasForeignKey(s => s.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<GeoMunicipality>()
            .WithMany()
            .HasForeignKey(s => s.MunicipalityId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => s.PlaceId).IsUnique().HasFilter("[PlaceId] IS NOT NULL");
        builder.HasIndex(s => s.Name);
        builder.HasIndex(s => s.CreId);
        builder.HasIndex(s => new { s.Latitude, s.Longitude });
    }
}