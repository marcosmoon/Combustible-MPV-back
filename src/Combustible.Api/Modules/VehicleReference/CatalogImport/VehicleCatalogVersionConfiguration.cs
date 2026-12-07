using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.VehicleReference.CatalogImport;

public class VehicleCatalogVersionConfiguration : IEntityTypeConfiguration<VehicleCatalogVersion>
{
    public void Configure(EntityTypeBuilder<VehicleCatalogVersion> builder)
    {
        builder.Property(v => v.Id).ValueGeneratedNever();
        builder.Property(v => v.Sha256).IsRequired().HasMaxLength(64).IsFixedLength().IsUnicode(false);
        builder.Property(v => v.SourceUrl).IsRequired().HasMaxLength(500);
        builder.Property(v => v.FileName).IsRequired().HasMaxLength(200);

        builder.HasIndex(v => new { v.Year, v.Sha256 }).IsUnique();
    }
}