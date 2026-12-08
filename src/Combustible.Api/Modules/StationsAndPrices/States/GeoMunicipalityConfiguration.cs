using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.StationsAndPrices.States;

public class GeoMunicipalityConfiguration : IEntityTypeConfiguration<GeoMunicipality>
{
    public void Configure(EntityTypeBuilder<GeoMunicipality> builder)
    {
        builder.ToTable("GeoMunicipalities");
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.CveMun).IsRequired().HasMaxLength(3).IsFixedLength();
        builder.Property(m => m.Name).IsRequired().HasMaxLength(100);

        builder.HasOne<State>()
            .WithMany()
            .HasForeignKey(m => m.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(m => new { m.StateId, m.CveMun }).IsUnique();
    }
}