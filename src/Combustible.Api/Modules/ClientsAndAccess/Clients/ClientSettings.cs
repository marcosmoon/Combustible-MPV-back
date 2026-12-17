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

    public DateTimeOffset CreatedAt { get; init; }

    public required string CreatedBy { get; init; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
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
}