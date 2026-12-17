using Combustible.Api.Modules.ClientsAndAccess.Clients;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.FuelLoads;

public class LoadCheckConfiguration : IEntityTypeConfiguration<LoadCheck>
{
    public void Configure(EntityTypeBuilder<LoadCheck> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_LoadChecks_Reason",
                "([Result] = 'NotEvaluated' AND [Reason] IS NOT NULL AND LEN([Reason]) > 0) OR ([Result] <> 'NotEvaluated' AND [Reason] IS NULL)");
            t.HasCheckConstraint(
                "CK_LoadChecks_Severity",
                "([Result] = 'Alert' AND [Severity] IS NOT NULL) OR ([Result] <> 'Alert' AND [Severity] IS NULL)");
        });

        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Control).HasConversion<string>().HasMaxLength(30);
        builder.Property(c => c.Result).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Severity).HasConversion<string>().HasMaxLength(10);
        builder.Property(c => c.Reason).HasMaxLength(200);

        builder.HasIndex(c => new { c.FuelLoadId, c.Control }).IsUnique();

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(c => c.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<FuelLoad>()
            .WithMany()
            .HasForeignKey(c => c.FuelLoadId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}