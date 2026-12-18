using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.Fleet.Drivers;
using Combustible.Api.Modules.Fleet.Routes;
using Combustible.Api.Modules.Fleet.Vehicles;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Combustible.Api.Modules.Fleet.Assignments;

/// <summary>A driver, vehicle and route of one day, with the planned km and the real trip by odometer.</summary>
public class Assignment
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public DateOnly Date { get; set; }

    public Guid DriverId { get; set; }

    public Guid VehicleId { get; set; }

    public Guid RouteId { get; set; }

    /// <summary>Copy of the route distance when it was assigned, so history does not change with the route.</summary>
    public decimal PlannedKm { get; set; }

    public int? OdometerStart { get; set; }

    public int? OdometerEnd { get; set; }

    /// <summary>Company margin in force when the trip was closed.</summary>
    public decimal? MarginPercent { get; set; }

    public string? Explanation { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}

public class AssignmentConfiguration : IEntityTypeConfiguration<Assignment>
{
    public void Configure(EntityTypeBuilder<Assignment> builder)
    {
        builder.ToTable("Assignments", t => t.HasCheckConstraint(
            "CK_Assignments_Odometer",
            "[OdometerEnd] IS NULL OR ([OdometerStart] IS NOT NULL AND [OdometerEnd] >= [OdometerStart])"));
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.PlannedKm).HasPrecision(8, 2);
        builder.Property(a => a.MarginPercent).HasPrecision(5, 2);
        builder.Property(a => a.Explanation).HasMaxLength(250);
        builder.Property(a => a.CreatedBy).IsRequired().HasMaxLength(100);
        builder.Property(a => a.UpdatedBy).HasMaxLength(100);
        builder.HasIndex(a => new { a.CompanyId, a.Date, a.DriverId }).IsUnique();
        builder.HasIndex(a => new { a.CompanyId, a.Date, a.VehicleId }).IsUnique();
        builder.HasOne<Client>().WithMany().HasForeignKey(a => a.CompanyId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Driver>().WithMany().HasForeignKey(a => a.DriverId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(a => a.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FleetRoute>().WithMany().HasForeignKey(a => a.RouteId).OnDelete(DeleteBehavior.Restrict);
    }
}