using System.Text.Json;

using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Vehicles;
using Combustible.Api.Modules.StationsAndPrices.Stations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.FuelLoads;

public class FuelLoadConfiguration : IEntityTypeConfiguration<FuelLoad>
{
    public void Configure(EntityTypeBuilder<FuelLoad> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_FuelLoads_CardNumber", "LEN([CardNumber]) > 0");
            t.HasCheckConstraint("CK_FuelLoads_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_FuelLoads_PricePerLiter", "[PricePerLiter] > 0");
            t.HasCheckConstraint("CK_FuelLoads_Liters", "[Liters] > 0");
            t.HasCheckConstraint("CK_FuelLoads_Odometer", "[Odometer] > 0");
            t.HasCheckConstraint("CK_FuelLoads_RouteKm", "[RouteKm] > 0");
            t.HasCheckConstraint("CK_FuelLoads_TicketAmount", "[TicketAmount] > 0");
        });

        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.CardNumber).HasMaxLength(50);
        builder.Property(l => l.VehicleCorrectedBy).HasMaxLength(100);
        builder.Property(l => l.ReleasedBy).HasMaxLength(100);
        builder.Property(l => l.ReleaseReason).HasMaxLength(140);
        builder.Property(l => l.Amount).HasPrecision(12, 2);
        builder.Property(l => l.PricePerLiter).HasPrecision(9, 3);
        builder.Property(l => l.Liters).HasPrecision(9, 2);
        builder.Property(l => l.RouteKm).HasPrecision(7, 2);
        builder.Property(l => l.TicketUuid).HasMaxLength(36);
        builder.Property(l => l.TicketAmount).HasPrecision(10, 2);
        builder.Property(l => l.Snapshot)
            .HasConversion(
                snapshot => JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web),
                json => JsonSerializer.Deserialize<LoadSnapshot>(json, JsonSerializerOptions.Web));
        builder.Property(l => l.Authorization).HasConversion<string>().HasMaxLength(20);
        builder.Property(l => l.CreatedBy).IsRequired().HasMaxLength(100);

        builder.HasIndex(l => new { l.CompanyId, l.LoadDate });
        builder.HasIndex(l => new { l.CompanyId, l.TicketUuid }).HasFilter("[TicketUuid] IS NOT NULL");

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(l => l.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<FuelStation>()
            .WithMany()
            .HasForeignKey(l => l.FuelStationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Driver>()
            .WithMany()
            .HasForeignKey(l => l.DriverId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Vehicle>()
            .WithMany()
            .HasForeignKey(l => l.VehicleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}