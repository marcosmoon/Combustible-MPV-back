using Combustible.Api.Modules.SourceMonitoring.ExternalSources;
using Combustible.Api.Modules.VehicleReference.CatalogImport;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncRunConfiguration : IEntityTypeConfiguration<DataSyncRun>
{
    public const string ActiveRunIndexName = "IX_DataSyncHistory_ActiveRun";

    public void Configure(EntityTypeBuilder<DataSyncRun> builder)
    {
        builder.ToTable("DataSyncHistory");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.ErrorMessage).HasMaxLength(1000);

        builder.HasOne<ExternalDataSource>()
            .WithMany()
            .HasForeignKey(r => r.ExternalDataSourceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany<VehicleCatalogVersion>()
            .WithOne()
            .HasForeignKey(v => v.DataSyncRunId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.ExternalDataSourceId)
            .IsUnique()
            .HasFilter("[Status] IN ('Requested', 'Running')")
            .HasDatabaseName(ActiveRunIndexName);

        builder.HasIndex(r => new { r.ExternalDataSourceId, r.RequestedAt });
    }
}