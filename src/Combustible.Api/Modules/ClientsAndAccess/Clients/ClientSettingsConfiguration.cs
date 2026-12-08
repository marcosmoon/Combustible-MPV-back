using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

public class ClientSettingsConfiguration : IEntityTypeConfiguration<ClientSettings>
{
    public void Configure(EntityTypeBuilder<ClientSettings> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClientSettings_PerformanceTolerancePercent", "[PerformanceTolerancePercent] >= 0 AND [PerformanceTolerancePercent] <= 100");
            t.HasCheckConstraint("CK_ClientSettings_PriceTolerancePercent", "[PriceTolerancePercent] >= 0 AND [PriceTolerancePercent] <= 100");
            t.HasCheckConstraint("CK_ClientSettings_DefaultKmPerDay", "[DefaultKmPerDay] > 0");
        });

        builder.HasKey(s => s.CompanyId);
        builder.Property(s => s.CompanyId).ValueGeneratedNever();
        builder.Property(s => s.PerformanceTolerancePercent).HasPrecision(5, 2);
        builder.Property(s => s.PriceTolerancePercent).HasPrecision(5, 2);
        builder.Property(s => s.DefaultKmPerDay).HasPrecision(8, 2);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(s => s.UpdatedBy).HasMaxLength(100);

        builder.HasOne<Client>().WithOne().HasForeignKey<ClientSettings>(s => s.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}