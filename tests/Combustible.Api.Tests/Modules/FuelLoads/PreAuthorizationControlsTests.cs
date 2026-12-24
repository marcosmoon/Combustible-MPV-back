using Combustible.Api.Modules.ClientsAndAccess.Clients;
using Combustible.Api.Modules.FuelLoads;

namespace Combustible.Api.Tests.Modules.FuelLoads;

public class PreAuthorizationControlsTests
{
    private static readonly Guid Vehicle = Guid.NewGuid();

    private static ControlInput Cap(
        decimal amount,
        decimal? routeKm = null,
        decimal? yield = 11.5m,
        decimal? tank = 80m,
        decimal? reference = 24m,
        decimal margin = 15m,
        DateOnly? loadDate = null,
        DateOnly? previousDate = null,
        decimal? kmPerDay = 140m,
        decimal defaultDistance = 120m,
        Guid? vehicle = null) =>
        new(
            Guid.NewGuid(),
            vehicle ?? Vehicle,
            TankLiters: tank,
            TankOrigin: tank is null ? null : LoadCheckValueOrigin.Catalog,
            ReferencePrice: reference,
            ReferenceOrigin: reference is null ? null : LoadCheckValueOrigin.Station,
            LoadDate: loadDate,
            PreviousLoadDate: previousDate,
            KmPerDay: kmPerDay,
            KmPerDayOrigin: kmPerDay is null ? null : LoadCheckValueOrigin.Vehicle,
            KmPerLiter: yield,
            KmPerLiterOrigin: yield is null ? null : LoadCheckValueOrigin.Catalog,
            Amount: amount,
            RouteKm: routeKm,
            CapMarginPercent: margin,
            DefaultDistanceKm: defaultDistance);

    private static decimal ValueOf(ControlOutcome outcome, string name) => outcome.Values!.Single(v => v.Name == name).Value;

    [Fact]
    public void Identity_PassesWhenTheSelfieMatches_AndAlertsCriticalWhenItDoesNot()
    {
        var passed = FuelControls.CheckIdentity(new ControlInput(null, null, FaceMatch: true));
        var alert = FuelControls.CheckIdentity(new ControlInput(null, null, FaceMatch: false));

        Assert.Equal(LoadCheckResult.Passed, passed.Result);
        Assert.Null(passed.Severity);
        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Critical, alert.Severity);
        Assert.Null(alert.Reason);
        Assert.False(string.IsNullOrWhiteSpace(alert.Formula));
    }

    [Fact]
    public void Gps_PassesWhenOnTheStation_AndAlertsCriticalWhenNot()
    {
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckGps(new ControlInput(null, null, GpsOnStation: true)).Result);
        var alert = FuelControls.CheckGps(new ControlInput(null, null, GpsOnStation: false));

        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Critical, alert.Severity);
    }

    [Fact]
    public void OdometerPhoto_PassesWithThePhoto_AndAlertsMediumWithout()
    {
        Assert.Equal(LoadCheckResult.Passed, FuelControls.CheckOdometerPhoto(new ControlInput(null, null, OdometerPhoto: true)).Result);
        var alert = FuelControls.CheckOdometerPhoto(new ControlInput(null, null, OdometerPhoto: false));

        Assert.Equal(LoadCheckResult.Alert, alert.Result);
        Assert.Equal(LoadCheckSeverity.Medium, alert.Severity);
    }

    [Fact]
    public void TheFlagControlsDefaultToPassedAndNeedNeitherDriverNorVehicle()
    {
        var input = new ControlInput(null, null);

        Assert.All(
            new[] { LoadControl.Identity, LoadControl.Gps, LoadControl.OdometerPhoto },
            control => Assert.Equal(LoadCheckResult.Passed, FuelControls.Check(control, input).Result));
    }

    [Fact]
    public void AmountCap_WorkedExampleWithARoute_ComputesTheCapFromTheUnroundedLiters()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 480m, routeKm: 209m));

        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(209m, ValueOf(outcome, "Distancia esperada"));
        Assert.Equal(18.17m, ValueOf(outcome, "Litros esperados"));
        Assert.Equal(501.60m, ValueOf(outcome, "Monto tope"));
        Assert.Equal(480m, ValueOf(outcome, "Monto de la carga"));
        Assert.Equal(LoadCheckValueOrigin.Capture, outcome.Values!.Single(v => v.Name == "Distancia esperada").Origin);
        Assert.Equal(FuelControls.AmountCapFormula, outcome.Formula);
    }

    [Theory]
    [InlineData("501.60", LoadCheckResult.Passed)]
    [InlineData("501.61", LoadCheckResult.Alert)]
    [InlineData("0.01", LoadCheckResult.Passed)]
    public void AmountCap_EqualToTheCapPassesAndOneCentOverAlerts(string amount, LoadCheckResult expected)
    {
        var outcome = FuelControls.CheckAmountCap(Cap(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), routeKm: 209m));

        Assert.Equal(expected, outcome.Result);
        Assert.Equal(expected == LoadCheckResult.Alert ? LoadCheckSeverity.Critical : null, outcome.Severity);
    }

    [Fact]
    public void AmountCap_WithAFarDistance_IsCappedByTheTank()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 2208m, routeKm: 1000m));

        Assert.Equal(80m, ValueOf(outcome, "Litros esperados"));
        Assert.Equal(2208m, ValueOf(outcome, "Monto tope"));
        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
        Assert.Equal(LoadCheckResult.Alert, FuelControls.CheckAmountCap(Cap(amount: 2208.01m, routeKm: 1000m)).Result);
    }

    [Fact]
    public void AmountCap_WithoutRoute_UsesTheDaysSinceThePreviousLoadTimesKmPerDay()
    {
        var day = new DateOnly(2026, 12, 10);
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, loadDate: day, previousDate: day.AddDays(-4)));

        Assert.Equal(4m, ValueOf(outcome, "Días desde la carga anterior"));
        Assert.Equal(140m, ValueOf(outcome, "Km por día"));
        Assert.Equal(560m, ValueOf(outcome, "Distancia esperada"));
        Assert.Equal(LoadCheckValueOrigin.Calculated, outcome.Values!.Single(v => v.Name == "Distancia esperada").Origin);
        Assert.Equal(LoadCheckValueOrigin.Vehicle, outcome.Values!.Single(v => v.Name == "Km por día").Origin);
        Assert.Equal(48.7m, ValueOf(outcome, "Litros esperados"));
    }

    [Fact]
    public void AmountCap_OnTheSameDayAsThePreviousLoad_UsesAtLeastAQuarterOfADay()
    {
        var day = new DateOnly(2026, 12, 10);
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, loadDate: day, previousDate: day, kmPerDay: 120m));

        Assert.Equal(0.25m, ValueOf(outcome, "Días desde la carga anterior"));
        Assert.Equal(30m, ValueOf(outcome, "Distancia esperada"));
    }

    [Fact]
    public void AmountCap_WithoutRouteNorPreviousLoad_UsesTheDefaultDistanceFromTheClientSettings()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, defaultDistance: 115m));

        var distance = outcome.Values!.Single(v => v.Name == "Distancia esperada");
        Assert.Equal(115m, distance.Value);
        Assert.Equal(LoadCheckValueOrigin.ClientSettings, distance.Origin);
        Assert.DoesNotContain(outcome.Values!, v => v.Name == "Días desde la carga anterior");
    }

    [Fact]
    public void AmountCap_ARouteShorterThanTheDaysSinceThePreviousLoad_DoesNotShrinkTheDistance()
    {
        var day = new DateOnly(2026, 12, 10);

        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, routeKm: 50m, loadDate: day, previousDate: day.AddDays(-9)));

        Assert.Equal(1260m, ValueOf(outcome, "Distancia esperada"));
        Assert.Equal(140m, ValueOf(outcome, "Km por día"));
    }

    [Fact]
    public void AmountCap_ARouteLongerThanTheDaysSinceThePreviousLoad_WinsOverThem()
    {
        var day = new DateOnly(2026, 12, 10);

        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, routeKm: 600m, loadDate: day, previousDate: day.AddDays(-2)));

        Assert.Equal(600m, ValueOf(outcome, "Distancia esperada"));
        Assert.DoesNotContain(outcome.Values!, v => v.Name == "Km por día");
    }

    [Fact]
    public void AmountCap_WithAZeroMargin_TheCapIsTheExpectedAmount()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 436.17m, routeKm: 209m, margin: 0m));

        Assert.Equal(436.17m, ValueOf(outcome, "Monto tope"));
        Assert.Equal(LoadCheckResult.Passed, outcome.Result);
    }

    [Fact]
    public void AmountCap_WithoutVehicle_IsNotEvaluated()
    {
        var input = new ControlInput(null, null, Amount: 100m);

        var outcome = FuelControls.CheckAmountCap(input);

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoLoadVehicleReason, outcome.Reason);
    }

    [Fact]
    public void AmountCap_WithoutYield_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, yield: null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoYieldReason, outcome.Reason);
    }

    [Fact]
    public void AmountCap_WithoutTank_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, tank: null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoTankReason, outcome.Reason);
    }

    [Fact]
    public void AmountCap_WithoutReferencePrice_IsNotEvaluated()
    {
        var outcome = FuelControls.CheckAmountCap(Cap(amount: 100m, reference: null));

        Assert.Equal(LoadCheckResult.NotEvaluated, outcome.Result);
        Assert.Equal(FuelControls.NoReferencePriceReason, outcome.Reason);
        Assert.Null(outcome.Values);
    }

    [Fact]
    public void TheDispatcherRoutesTheFourNewControls()
    {
        var input = Cap(amount: 480m, routeKm: 209m);

        Assert.Equal(FuelControls.CheckIdentity(input).Result, FuelControls.Check(LoadControl.Identity, input).Result);
        Assert.Equal(FuelControls.CheckGps(input).Result, FuelControls.Check(LoadControl.Gps, input).Result);
        Assert.Equal(FuelControls.CheckOdometerPhoto(input).Result, FuelControls.Check(LoadControl.OdometerPhoto, input).Result);
        Assert.Equal(FuelControls.CheckAmountCap(input).Values, FuelControls.Check(LoadControl.AmountCap, input).Values);
    }

    private static CompanySettings Settings(
        ControlMode identity = ControlMode.Blocking,
        ControlMode amountCap = ControlMode.Blocking,
        ControlMode gps = ControlMode.Informative,
        ControlMode photo = ControlMode.Informative) =>
        new(20m, 5m, 120m, 2m, 22, 6, 15m, 120m, 5, 1m, identity, amountCap, gps, photo, true, null, 10m);

    private static Dictionary<LoadControl, ControlOutcome> Outcomes(params LoadControl[] alerts) =>
        LoadCheckRules.PreAuthorizationControls.ToDictionary(
            control => control,
            control => alerts.Contains(control)
                ? new ControlOutcome(LoadCheckResult.Alert, LoadCheckSeverity.Critical, null)
                : new ControlOutcome(LoadCheckResult.Passed, null, null));

    [Fact]
    public void Authorize_WithNoAlerts_IsAuthorized() =>
        Assert.Equal(LoadAuthorization.Authorized, LoadCheckRules.Authorize(Outcomes(), Settings()));

    [Theory]
    [InlineData(LoadControl.Identity)]
    [InlineData(LoadControl.AmountCap)]
    public void Authorize_WithABlockingAlert_IsUnauthorized(LoadControl control) =>
        Assert.Equal(LoadAuthorization.Unauthorized, LoadCheckRules.Authorize(Outcomes(control), Settings()));

    [Theory]
    [InlineData(LoadControl.Gps)]
    [InlineData(LoadControl.OdometerPhoto)]
    public void Authorize_WithAnInformativeAlert_StaysAuthorized(LoadControl control) =>
        Assert.Equal(LoadAuthorization.Authorized, LoadCheckRules.Authorize(Outcomes(control), Settings()));

    [Fact]
    public void Authorize_FollowsTheModesOfTheCompany()
    {
        var swapped = Settings(ControlMode.Informative, ControlMode.Informative, ControlMode.Blocking, ControlMode.Blocking);

        Assert.Equal(LoadAuthorization.Authorized, LoadCheckRules.Authorize(Outcomes(LoadControl.Identity, LoadControl.AmountCap), swapped));
        Assert.Equal(LoadAuthorization.Unauthorized, LoadCheckRules.Authorize(Outcomes(LoadControl.Gps), swapped));
        Assert.Equal(LoadAuthorization.Unauthorized, LoadCheckRules.Authorize(Outcomes(LoadControl.OdometerPhoto), swapped));
    }

    [Fact]
    public void Authorize_NotEvaluatedNeverBlocks()
    {
        var outcomes = Outcomes();
        outcomes[LoadControl.AmountCap] = ControlOutcome.NotEvaluated("sin precio");

        Assert.Equal(LoadAuthorization.Authorized, LoadCheckRules.Authorize(outcomes, Settings()));
    }
}