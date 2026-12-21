using Combustible.Api.Modules.AuditLog;

namespace Combustible.Api.Tests.Modules.AuditLog;

public class AuditDiffTests
{
    private enum Mode
    {
        Blocking,
        Informative,
    }

    private sealed record Rules(decimal Tolerance, int Days, string? Note, Mode Mode, decimal? Price, bool Enabled = true);

    private sealed class WithComplexMembers
    {
        public string Name { get; init; } = "";

        public List<string> Tags { get; init; } = [];

        public object? Payload { get; init; }
    }

    [Fact]
    public void Changes_WithPartialChanges_ReturnsOnlyTheFieldsThatChanged()
    {
        var before = new Rules(20m, 5, "a", Mode.Blocking, null);
        var after = before with { Tolerance = 12.5m, Mode = Mode.Informative };

        var changes = AuditDiff.Changes(before, after);

        Assert.NotNull(changes);
        Assert.Equal(["Mode", "Tolerance"], changes.Before.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(20m, changes.Before["Tolerance"]);
        Assert.Equal(12.5m, changes.After["Tolerance"]);
        Assert.Equal(Mode.Blocking, changes.Before["Mode"]);
        Assert.Equal(Mode.Informative, changes.After["Mode"]);
        Assert.Equal(["Mode", "Tolerance"], changes.After.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Changes_WithoutChanges_ReturnsNull()
    {
        var before = new Rules(20m, 5, "a", Mode.Blocking, 10m);
        var after = before with { };

        Assert.Null(AuditDiff.Changes(before, after));
    }

    [Fact]
    public void Changes_IgnoresTheScaleOfDecimals() =>
        Assert.Null(AuditDiff.Changes(new Rules(8m, 5, null, Mode.Blocking, null), new Rules(8.00m, 5, null, Mode.Blocking, null)));

    [Fact]
    public void Changes_WhenAValueBecomesNull_ReportsTheNull()
    {
        var before = new Rules(20m, 5, "motivo", Mode.Blocking, 10m);
        var after = before with { Note = null, Price = null };

        var changes = AuditDiff.Changes(before, after);

        Assert.NotNull(changes);
        Assert.Equal("motivo", changes.Before["Note"]);
        Assert.Null(changes.After["Note"]);
        Assert.Equal(10m, changes.Before["Price"]);
        Assert.Null(changes.After["Price"]);
        Assert.Equal(2, changes.Before.Count);
    }

    [Fact]
    public void Changes_WhenAValueBecomesNotNull_ReportsTheNewValue()
    {
        var before = new Rules(20m, 5, null, Mode.Blocking, null);
        var after = before with { Price = 21.5m };

        var changes = AuditDiff.Changes(before, after);

        Assert.NotNull(changes);
        Assert.Null(changes.Before["Price"]);
        Assert.Equal(21.5m, changes.After["Price"]);
    }

    [Fact]
    public void Changes_OnlyComparesSimpleProperties()
    {
        var before = new WithComplexMembers { Name = "a", Tags = ["x"], Payload = new object() };
        var after = new WithComplexMembers { Name = "b", Tags = ["y"], Payload = new object() };

        var changes = AuditDiff.Changes(before, after);

        Assert.NotNull(changes);
        Assert.Equal(["Name"], changes.Before.Keys);
    }

    [Fact]
    public void Changes_WithNullRecords_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => AuditDiff.Changes<Rules>(null!, new Rules(1m, 1, null, Mode.Blocking, null)));
        Assert.Throws<ArgumentNullException>(() => AuditDiff.Changes(new Rules(1m, 1, null, Mode.Blocking, null), null!));
    }
}