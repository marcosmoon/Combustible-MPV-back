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
            t.HasCheckConstraint("CK_ClientSettings_SplittingWindowHours", "[SplittingWindowHours] > 0 AND [SplittingWindowHours] <= 168");
            t.HasCheckConstraint("CK_ClientSettings_RestrictedHoursStart", "[RestrictedHoursStart] >= 0 AND [RestrictedHoursStart] <= 23");
            t.HasCheckConstraint("CK_ClientSettings_RestrictedHoursEnd", "[RestrictedHoursEnd] >= 0 AND [RestrictedHoursEnd] <= 23");
            t.HasCheckConstraint("CK_ClientSettings_CapMarginPercent", "[CapMarginPercent] >= 0 AND [CapMarginPercent] <= 100");
            t.HasCheckConstraint("CK_ClientSettings_DefaultDistanceKm", "[DefaultDistanceKm] > 0");
            t.HasCheckConstraint("CK_ClientSettings_TicketDeadlineDays", "[TicketDeadlineDays] >= 1 AND [TicketDeadlineDays] <= 90");
            t.HasCheckConstraint("CK_ClientSettings_TicketAmountTolerancePercent", "[TicketAmountTolerancePercent] >= 0 AND [TicketAmountTolerancePercent] <= 100");
            t.HasCheckConstraint("CK_ClientSettings_FixedPricePerLiter", "[FixedPricePerLiter] IS NULL OR [FixedPricePerLiter] > 0");
            t.HasCheckConstraint("CK_ClientSettings_DeviationMarginPercent", "[DeviationMarginPercent] >= 0 AND [DeviationMarginPercent] <= 100");
        });

        builder.Property(s => s.FixedPricePerLiter).HasPrecision(6, 2);
        builder.Property(s => s.DeviationMarginPercent).HasPrecision(5, 2);
        builder.HasKey(s => s.CompanyId);
        builder.Property(s => s.CompanyId).ValueGeneratedNever();
        builder.Property(s => s.PerformanceTolerancePercent).HasPrecision(5, 2);
        builder.Property(s => s.PriceTolerancePercent).HasPrecision(5, 2);
        builder.Property(s => s.DefaultKmPerDay).HasPrecision(8, 2);
        builder.Property(s => s.SplittingWindowHours).HasPrecision(4, 1);
        builder.Property(s => s.CapMarginPercent).HasPrecision(5, 2);
        builder.Property(s => s.DefaultDistanceKm).HasPrecision(7, 2);
        builder.Property(s => s.TicketAmountTolerancePercent).HasPrecision(5, 2);
        builder.Property(s => s.IdentityMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.AmountCapMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.GpsMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.OdometerPhotoMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(s => s.UpdatedBy).HasMaxLength(100);

        builder.HasOne<Client>().WithOne().HasForeignKey<ClientSettings>(s => s.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}