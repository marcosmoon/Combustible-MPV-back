using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Drivers;

public class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.CorporateUserId).IsRequired().HasMaxLength(100);
        builder.Property(d => d.Name).IsRequired().HasMaxLength(250);
        builder.Property(d => d.Email).HasMaxLength(250);
        builder.Property(d => d.CardNumber).HasMaxLength(50);
        builder.Property(d => d.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(d => d.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(d => new { d.CompanyId, d.CorporateUserId }).IsUnique();

        // A card resolves to one driver only (DriverLookup); also speeds up the lookup by card.
        builder.HasIndex(d => new { d.CompanyId, d.CardNumber })
            .IsUnique()
            .HasFilter("[CardNumber] IS NOT NULL");

        builder.Property(d => d.AppUserId).HasMaxLength(100);
        builder.HasIndex(d => d.AppUserId)
            .IsUnique()
            .HasFilter("[AppUserId] IS NOT NULL");

        builder.HasOne<Client>().WithMany().HasForeignKey(d => d.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(d => d.VehicleId).OnDelete(DeleteBehavior.Restrict);
    }
}