using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncErrorConfiguration : IEntityTypeConfiguration<DataSyncError>
{
    public void Configure(EntityTypeBuilder<DataSyncError> builder)
    {
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.FileName).IsRequired().HasMaxLength(200);
        builder.Property(e => e.Reason).IsRequired().HasMaxLength(200);
        builder.Property(e => e.RawLine).HasMaxLength(DataSyncError.RawLineMaxLength);

        builder.HasOne<DataSyncRun>()
            .WithMany()
            .HasForeignKey(e => e.DataSyncRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => e.DataSyncRunId);
    }
}