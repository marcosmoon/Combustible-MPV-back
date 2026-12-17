namespace Combustible.Api.Modules.ClientsAndAccess.ReportPeriods;

/// <summary>Report whose period filter is configured per company.</summary>
public enum ReportScope
{
    Dashboard,
    Performance,
}

/// <summary>One option (a number of days) of a report period filter of a company.</summary>
public class ReportPeriod
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public ReportScope Scope { get; init; }

    public int Days { get; set; }

    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Periods every company starts with.</summary>
public static class ReportPeriodDefaults
{
    public const int MinDays = 1;

    public const int MaxDays = 365;

    public const int MaxPerScope = 12;

    private static readonly IReadOnlyDictionary<ReportScope, (int[] Days, int DefaultDays)> ByScope =
        new Dictionary<ReportScope, (int[], int)>
        {
            [ReportScope.Dashboard] = ([7, 30, 90], 30),
            [ReportScope.Performance] = ([30, 90, 180], 90),
        };

    public static IEnumerable<ReportScope> Scopes => ByScope.Keys;

    public static IEnumerable<ReportPeriod> CreateFor(Guid companyId, ReportScope scope, DateTimeOffset now)
    {
        var (days, defaultDays) = ByScope[scope];
        return days.Select(d => new ReportPeriod
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Scope = scope,
            Days = d,
            IsDefault = d == defaultDays,
            CreatedAt = now,
        });
    }

    public static IEnumerable<ReportPeriod> CreateForAllScopes(Guid companyId, DateTimeOffset now) =>
        Scopes.SelectMany(scope => CreateFor(companyId, scope, now));
}