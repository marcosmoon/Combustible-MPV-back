using Combustible.Api.Modules.Fleet.Assignments;

namespace Combustible.Api.Tests.Modules.Fleet;

public class AssignmentWeekTests
{
    private static readonly Guid Marta = Guid.NewGuid();
    private static readonly Guid Sofia = Guid.NewGuid();
    private static readonly Guid MartasVan = Guid.NewGuid();
    private static readonly Guid SofiasVan = Guid.NewGuid();
    private static readonly Guid Route = Guid.NewGuid();
    private static readonly DateOnly Monday = new(2026, 10, 26);
    private static readonly DateOnly Saturday = new(2026, 10, 31);

    private static readonly WeekDriverData[] Drivers =
    [
        new(Marta, "Marta Rivas", MartasVan),
        new(Sofia, "Sofía Cano", SofiasVan),
    ];

    private static readonly Dictionary<Guid, string> Plates = new() { [MartasVan] = "UFR-482-A", [SofiasVan] = "UFR-517-B" };
    private static readonly Dictionary<Guid, string> Routes = new() { [Route] = "Norte" };

    private static WeekResponse Build(params WeekAssignmentData[] assignments) =>
        AssignmentWeekService.Build(Monday, Drivers, assignments, Plates, Routes);

    [Theory]
    [InlineData("2026-10-26", "2026-10-26")]
    [InlineData("2026-10-31", "2026-10-26")]
    [InlineData("2026-11-01", "2026-10-26")]
    [InlineData("2026-11-02", "2026-11-02")]
    public void MondayOf_GivesTheMondayOfTheWeek(string date, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), AssignmentWeekService.MondayOf(DateOnly.Parse(date)));

    [Fact]
    public void Build_HasSevenDaysPerDriverAndFreeCellsWithoutAssignments()
    {
        var week = Build();

        Assert.Equal(new DateOnly(2026, 11, 1), week.To);
        Assert.All(week.Drivers, d => Assert.Equal(7, d.Days.Count));
        Assert.All(week.Drivers.SelectMany(d => d.Days), c => Assert.Null(c.AssignmentId));
        Assert.Equal("UFR-482-A", week.Drivers[0].UsualPlate);
    }

    [Fact]
    public void Build_AnAssignmentFillsItsCell()
    {
        var week = Build(new WeekAssignmentData(Guid.NewGuid(), Saturday, Marta, MartasVan, Route, false));

        var cell = week.Drivers[0].Days[5];
        Assert.Equal(("UFR-482-A", "Norte", (string?)null), (cell.VehiclePlate, cell.RouteName, cell.Note));
        Assert.False(cell.Substitution);
    }

    [Fact]
    public void Build_SofiaCoveringMartasVan_MarksTheSubstitutionAndMartaFree()
    {
        var week = Build(new WeekAssignmentData(Guid.NewGuid(), Saturday, Sofia, MartasVan, Route, false));

        Assert.Equal("Sustituye a Marta Rivas", week.Drivers[1].Days[5].Note);
        Assert.True(week.Drivers[1].Days[5].Substitution);
        var marta = week.Drivers[0].Days[5];
        Assert.Null(marta.AssignmentId);
        Assert.Equal("Libre, la cubre Sofía Cano", marta.Note);
        Assert.Null(week.Drivers[0].Days[4].Note);
    }
}