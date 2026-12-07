using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.SourceMonitoring.ExternalSources;

public class ExternalDataSourceConfiguration : IEntityTypeConfiguration<ExternalDataSource>
{
    public void Configure(EntityTypeBuilder<ExternalDataSource> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Code).IsRequired().HasMaxLength(30);
        builder.Property(s => s.Name).IsRequired().HasMaxLength(100);

        builder.HasIndex(s => s.Code).IsUnique();

        builder.HasData(new ExternalDataSource
        {
            Id = ExternalDataSource.ConueeId,
            Code = SourceCodes.Conuee,
            Name = "CONUEE – Catálogo de rendimientos",
        });
    }
}