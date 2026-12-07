using Combustible.Api.Common.Time;

namespace Combustible.Api.Tests.Common;

public class MexicoTimeTests
{
    [Fact]
    public void EndOfDay_IsMidnightInMexicoCity() =>
        Assert.Equal(
            new DateTimeOffset(2026, 1, 11, 6, 0, 0, TimeSpan.Zero),
            MexicoTime.EndOfDay(new DateOnly(2026, 1, 10)));

    [Fact]
    public void EndOfDay_OfTheLastRepresentableDate_DoesNotOverflow() =>
        Assert.Equal(DateTimeOffset.MaxValue, MexicoTime.EndOfDay(DateOnly.MaxValue));
}