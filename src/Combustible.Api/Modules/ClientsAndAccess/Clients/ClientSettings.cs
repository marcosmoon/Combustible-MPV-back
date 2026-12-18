namespace Combustible.Api.Modules.ClientsAndAccess.Clients;

/// <summary>Evaluation parameters of an activated client.</summary>
public class ClientSettings
{
    /// <summary>Same value as <see cref="Client.Id"/>; one settings row per client.</summary>
    public Guid CompanyId { get; init; }

    public decimal PerformanceTolerancePercent { get; set; }

    public decimal PriceTolerancePercent { get; set; }

    public decimal DefaultKmPerDay { get; set; }

    /// <summary>Two loads of the same vehicle closer than this many hours count as splitting.</summary>
    public decimal SplittingWindowHours { get; set; }

    /// <summary>First hour (0-23) of the restricted fueling schedule.</summary>
    public byte RestrictedHoursStart { get; set; }

    /// <summary>Hour (0-23) the restricted schedule ends; the window crosses midnight when it is before the start.</summary>
    public byte RestrictedHoursEnd { get; set; }

    /// <summary>Margin (percent) over the expected amount before a load exceeds the amount cap.</summary>
    public decimal CapMarginPercent { get; set; }

    /// <summary>Distance the amount cap assumes when the load has no route km and the vehicle has no previous load.</summary>
    public decimal DefaultDistanceKm { get; set; }

    /// <summary>Days after the load date a ticket can still be attached before the verification deadline control alerts.</summary>
    public int TicketDeadlineDays { get; set; }

    /// <summary>Largest difference (percent of the load amount) between the ticket amount and the load amount.</summary>
    public decimal TicketAmountTolerancePercent { get; set; }

    /// <summary>Whether calculated routes may use toll roads.</summary>
    public bool AllowTollRoads { get; set; }

    /// <summary>Price per liter for route estimates; null uses the zone reference price.</summary>
    public decimal? FixedPricePerLiter { get; set; }

    /// <summary>Difference (percent) between real and planned km of a trip before an explanation is required.</summary>
    public decimal DeviationMarginPercent { get; set; }

    public ControlMode IdentityMode { get; set; }

    public ControlMode AmountCapMode { get; set; }

    public ControlMode GpsMode { get; set; }

    public ControlMode OdometerPhotoMode { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>Whether a failed pre-authorization control stops the load (<c>Blocking</c>) or only raises an alert (<c>Informative</c>).</summary>
public enum ControlMode
{
    Blocking,
    Informative,
}

public static class ClientSettingsDefaults
{
    public const decimal PerformanceTolerancePercent = 20m;

    public const decimal PriceTolerancePercent = 5m;

    public const decimal DefaultKmPerDay = 120m;

    /// <summary>Largest value the decimal(8,2) column can store.</summary>
    public const decimal MaxKmPerDay = 999_999.99m;

    public const decimal SplittingWindowHours = 2m;

    /// <summary>Largest window: one week.</summary>
    public const decimal MaxSplittingWindowHours = 168m;

    public const byte RestrictedHoursStart = 22;

    public const byte RestrictedHoursEnd = 6;

    public const int MaxHour = 23;

    public const decimal CapMarginPercent = 15m;

    public const decimal DefaultDistanceKm = 120m;

    /// <summary>Largest value the decimal(7,2) column can store.</summary>
    public const decimal MaxDefaultDistanceKm = 9_999.99m;

    public const int TicketDeadlineDays = 5;

    public const int MinTicketDeadlineDays = 1;

    public const int MaxTicketDeadlineDays = 90;

    public const decimal TicketAmountTolerancePercent = 1m;

    public const bool AllowTollRoads = true;

    public const decimal DeviationMarginPercent = 10m;

    public const decimal MaxFixedPricePerLiter = 999.99m;

    public const ControlMode IdentityMode = ControlMode.Blocking;

    public const ControlMode AmountCapMode = ControlMode.Blocking;

    public const ControlMode GpsMode = ControlMode.Informative;

    public const ControlMode OdometerPhotoMode = ControlMode.Informative;
}