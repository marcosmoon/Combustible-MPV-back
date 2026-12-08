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
        },
        new ExternalDataSource
        {
            Id = ExternalDataSource.CneId,
            Code = SourceCodes.Cne,
            Name = "CNE – Estaciones y precios",
            DailyAt = new TimeOnly(19, 0),
            RetryCount = 3,
            RetryIntervalMinutes = 30,
        },
        new ExternalDataSource
        {
            Id = ExternalDataSource.InegiMgnId,
            Code = SourceCodes.InegiMgn,
            Name = "INEGI – Marco Geoestadístico",
        });
    }
}