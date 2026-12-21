using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Modules.Alerts;

/// <summary>Open alerts of one severity that share vehicle, load date and review status.</summary>
public record AlertGroup(Guid? VehicleId, DateOnly LoadDate, LoadCheckSeverity Severity, AlertReviewStatus Status, int Count);

/// <summary>Open alerts of one severity that share the driver of their load and review status.</summary>
public record DriverAlertGroup(Guid? DriverId, LoadCheckSeverity Severity, AlertReviewStatus Status, int Count);

/// <summary>Risk score of a vehicle: the sum of its open alerts weighted by severity. Reviewed alerts do not count.</summary>
public static class AlertScoring
{
    public const int CriticalWeight = 10;
    public const int MediumWeight = 4;
    public const int LowWeight = 1;

    public static int WeightOf(LoadCheckSeverity severity) => severity switch
    {
        LoadCheckSeverity.Critical => CriticalWeight,
        LoadCheckSeverity.Medium => MediumWeight,
        LoadCheckSeverity.Low => LowWeight,
        _ => throw new ArgumentOutOfRangeException(nameof(severity)),
    };

    public static int Score(int critical, int medium, int low) =>
        (critical * CriticalWeight) + (medium * MediumWeight) + (low * LowWeight);

    /// <summary>Open alerts per severity of the groups that belong to <paramref name="vehicleId"/>.</summary>
    public static VehicleAlertCounts CountsOf(IEnumerable<AlertGroup> groups, Guid? vehicleId)
    {
        var open = groups.Where(g => g.VehicleId == vehicleId && g.Status == AlertReviewStatus.Open).ToList();
        return new VehicleAlertCounts(
            open.Where(g => g.Severity == LoadCheckSeverity.Critical).Sum(g => g.Count),
            open.Where(g => g.Severity == LoadCheckSeverity.Medium).Sum(g => g.Count),
            open.Where(g => g.Severity == LoadCheckSeverity.Low).Sum(g => g.Count));
    }

    /// <summary>Open alerts per severity of the groups that belong to <paramref name="driverId"/>.</summary>
    public static VehicleAlertCounts CountsOfDriver(IEnumerable<DriverAlertGroup> groups, Guid? driverId)
    {
        var open = groups.Where(g => g.DriverId == driverId && g.Status == AlertReviewStatus.Open).ToList();
        return new VehicleAlertCounts(
            open.Where(g => g.Severity == LoadCheckSeverity.Critical).Sum(g => g.Count),
            open.Where(g => g.Severity == LoadCheckSeverity.Medium).Sum(g => g.Count),
            open.Where(g => g.Severity == LoadCheckSeverity.Low).Sum(g => g.Count));
    }
}

public record VehicleAlertCounts(int Critical, int Medium, int Low)
{
    public int Score => AlertScoring.Score(Critical, Medium, Low);
}