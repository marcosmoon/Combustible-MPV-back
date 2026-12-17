using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

public class ReportPeriodConfiguration : IEntityTypeConfiguration<ReportPeriod>
{
    public void Configure(EntityTypeBuilder<ReportPeriod> builder)
    {
        builder.ToTable("ReportPeriods", t => t.HasCheckConstraint("CK_ReportPeriods_Days", "[Days] >= 1 AND [Days] <= 365"));

        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Scope).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(p => new { p.CompanyId, p.Scope, p.Days }).IsUnique();
        // At most one default period per report of a company.
        builder.HasIndex(p => new { p.CompanyId, p.Scope }).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("IX_ReportPeriods_CompanyId_Scope_Default");

        builder.HasOne<Client>().WithMany().HasForeignKey(p => p.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}