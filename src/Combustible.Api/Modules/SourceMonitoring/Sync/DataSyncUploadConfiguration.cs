using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public class DataSyncUploadConfiguration : IEntityTypeConfiguration<DataSyncUpload>
{
    public void Configure(EntityTypeBuilder<DataSyncUpload> builder)
    {
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.FileName).IsRequired().HasMaxLength(200);
        builder.Property(u => u.Content).IsRequired().HasColumnType("varbinary(max)");

        builder.HasOne<DataSyncRun>()
            .WithMany()
            .HasForeignKey(u => u.DataSyncRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(u => u.DataSyncRunId);
    }
}