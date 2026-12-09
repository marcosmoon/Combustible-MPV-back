namespace Combustible.Api.Modules.Fleet.Drivers;

/// <summary>A corporate user marked as a driver of the company; only the usual vehicle is ours, the card comes from the corporate directory.</summary>
public class Driver
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    /// <summary>Id of the user in the corporate directory.</summary>
    public required string CorporateUserId { get; init; }

    /// <summary>Copy of the corporate name and email so lists do not depend on the directory.</summary>
    public required string Name { get; init; }

    public string? Email { get; init; }

    public Guid? VehicleId { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}