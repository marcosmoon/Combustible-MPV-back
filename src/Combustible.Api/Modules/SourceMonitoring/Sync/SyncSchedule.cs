namespace Combustible.Api.Modules.SourceMonitoring.Sync;

public record ScheduledAttempt(int AttemptNumber, DataSyncStatus Status, DateTime RequestedAtLocal);

/// <summary>Daily schedule with retries. All times are local to Mexico City.</summary>
public static class SyncSchedule
{
    /// <returns>The attempt number that is due now, or null.</returns>
    public static int? NextAttempt(
        DateTime now,
        TimeOnly dailyAt,
        int retryCount,
        TimeSpan retryInterval,
        IReadOnlyCollection<ScheduledAttempt> todayAttempts)
    {
        // A finished attempt closes the day; a pending one must finish first.
        if (todayAttempts.Any(a => a.Status != DataSyncStatus.Failed))
        {
            return null;
        }

        var last = todayAttempts.MaxBy(a => a.AttemptNumber);
        var next = (last?.AttemptNumber ?? 0) + 1;
        if (next > retryCount + 1)
        {
            return null;
        }

        var due = DateOnly.FromDateTime(now).ToDateTime(dailyAt) + (retryInterval * (next - 1));

        // After a late start, retries stay spaced instead of firing back to back.
        var spaced = last is null || now - last.RequestedAtLocal >= retryInterval;
        return now >= due && spaced ? next : null;
    }
}