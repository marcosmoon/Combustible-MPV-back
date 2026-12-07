using Combustible.Api.Modules.SourceMonitoring.Sync;

namespace Combustible.Api.Tests.Modules.SourceMonitoring;

public class SyncScheduleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    private static DateTime At(int hour, int minute) => new(2026, 12, 7, hour, minute, 0);

    private static int? Next(DateTime now, params ScheduledAttempt[] attempts) =>
        SyncSchedule.NextAttempt(now, new TimeOnly(19, 0), retryCount: 3, Interval, attempts);

    private static ScheduledAttempt Attempt(int number, int hour, int minute, DataSyncStatus status = DataSyncStatus.Failed) =>
        new(number, status, At(hour, minute));

    [Fact]
    public void BeforeTheScheduledTime_NothingIsDue() => Assert.Null(Next(At(18, 59)));

    [Fact]
    public void AtTheScheduledTime_FirstAttemptIsDue() => Assert.Equal(1, Next(At(19, 0)));

    [Fact]
    public void FailedAttempt_IsRetriedAfterTheInterval()
    {
        Assert.Null(Next(At(19, 29), Attempt(1, 19, 0)));
        Assert.Equal(2, Next(At(19, 30), Attempt(1, 19, 0)));
    }

    [Theory]
    [InlineData(DataSyncStatus.Succeeded)]
    [InlineData(DataSyncStatus.NoChanges)]
    [InlineData(DataSyncStatus.Requested)]
    [InlineData(DataSyncStatus.Running)]
    public void FinishedOrPendingAttempt_BlocksFurtherAttempts(DataSyncStatus status) =>
        Assert.Null(Next(At(23, 0), Attempt(1, 19, 0, status)));

    [Fact]
    public void AfterTheFirstAttemptAndThreeRetries_NothingElseIsDue() =>
        Assert.Null(Next(At(23, 0), Attempt(1, 19, 0), Attempt(2, 19, 30), Attempt(3, 20, 0), Attempt(4, 20, 30)));

    [Fact]
    public void LateStart_RetriesStaySpaced()
    {
        Assert.Equal(1, Next(At(22, 0)));
        Assert.Null(Next(At(22, 5), Attempt(1, 22, 0)));
        Assert.Equal(2, Next(At(22, 30), Attempt(1, 22, 0)));
    }
}