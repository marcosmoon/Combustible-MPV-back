namespace Combustible.Api.Common.Time;

/// <summary>Business dates and schedules are expressed in Mexico City time.</summary>
public static class MexicoTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Mexico_City");

    public static DateTime ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone).DateTime;

    /// <summary>Today's date in Mexico City.</summary>
    public static DateOnly Today(TimeProvider timeProvider) => DateOnly.FromDateTime(ToLocal(timeProvider.GetUtcNow()));

    /// <summary>The first instant after <paramref name="date"/> ends in Mexico City.</summary>
    public static DateTimeOffset EndOfDay(DateOnly date)
    {
        if (date == DateOnly.MaxValue)
        {
            return DateTimeOffset.MaxValue;
        }

        var nextMidnight = date.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(nextMidnight, Zone.GetUtcOffset(nextMidnight)).ToUniversalTime();
    }
}